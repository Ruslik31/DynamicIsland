using System.Windows.Threading;
using DynamicIsland.Discord;

namespace DynamicIsland;

/// <summary>
/// Состояние Discord для острова: гибридный контроллер, поддерживающий как нативный
/// Discord RPC (\\.\pipe\discord-ipc-0), не требующий модификаций клиента, так и
/// классический локальный WebSocket-мост для BetterDiscord / Vesktop.
/// Все события передаются в поток интерфейса (Dispatcher).
/// </summary>
sealed partial class DiscordService : IDisposable
{
    static readonly VoiceState NoCall = new(null, [], false, false);

    readonly Dispatcher _dispatcher;
    readonly string? _bridgeDirectory;
    readonly Func<DiscordRpcClient> _rpcFactory;
    DiscordBridgeServer _bridge;
    bool _bridgeRunning, _demo;
    DiscordRpcClient _rpc;
    readonly HashSet<string> _speaking = [];

    DispatcherTimer? _demoTimer;
    DiscordUser? _bridgeUser;
    string? _bridgeVersion;
    VoiceState _bridgeVoice = NoCall;
    VoiceState _rpcVoice = NoCall;

    public DiscordService(Dispatcher dispatcher, string? bridgeDirectory = null, Func<DiscordRpcClient>? rpcFactory = null)
    {
        _dispatcher = dispatcher;
        _bridgeDirectory = bridgeDirectory;
        _rpcFactory = rpcFactory ?? (() => new DiscordRpcClient(bridgeDirectory));

        _rpc = CreateRpcClient();

        _bridge = CreateBridge();
    }

    DiscordBridgeServer CreateBridge()
    {
        var bridge = new DiscordBridgeServer(_bridgeDirectory);
        // A callback already queued on the UI thread can outlive its bridge.
        void PostCurrent(Action action) => Post(() =>
        {
            if (ReferenceEquals(_bridge, bridge) && Started) action();
        });

        bridge.AckReceived += frame =>
        {
            if (frame["id"]?.GetValue<string>() is { } id && frame["ok"]?.GetValue<bool>() is bool ok)
                PostCurrent(() => OnBridgeResult(id, ok));
        };
        bridge.FiltersChanged += available => PostCurrent(() =>
        {
            FiltersAvailable = available;
            StatusChanged?.Invoke();
        });
        bridge.Connected += hello => PostCurrent(() => OnBridgeLinked(hello));
        bridge.Disconnected += () => PostCurrent(OnBridgeUnlinked);
        bridge.SelfChanged += user => PostCurrent(() => { _bridgeUser = user; if (!_rpc.IsConnected) Me = user; });
        bridge.VoiceChanged += state => PostCurrent(() => OnBridgeVoice(state));
        bridge.SpeakingChanged += (id, on) => PostCurrent(() => { OnSpeaking(false, id, on); });
        bridge.MessageReceived += message => PostCurrent(() => MessageReceived?.Invoke(message));
        return bridge;
    }

    DiscordRpcClient CreateRpcClient()
    {
        var rpc = _rpcFactory();
        // Ignore queued callbacks from a client retired by Stop().
        void PostCurrent(Action action) => Post(() =>
        {
            if (ReferenceEquals(_rpc, rpc) && Started) action();
        });

        rpc.AuthorizationChanged += () => PostCurrent(() => StatusChanged?.Invoke());
        rpc.Connected += user => PostCurrent(() => OnRpcLinked(user));
        rpc.Disconnected += () => PostCurrent(OnRpcUnlinked);
        rpc.SelfChanged += user => PostCurrent(() => { if (rpc.IsConnected) Me = user; });
        rpc.VoiceChanged += state => PostCurrent(() => OnRpcVoice(state));
        rpc.SpeakingChanged += (id, on) => PostCurrent(() => { OnSpeaking(true, id, on); });
        // Derive movements once, from the roster actually displayed by the island.
        return rpc;
    }

    public bool Linked => _rpc.IsConnected || _bridge.IsConnected;

    public bool IsRpcConnected => _rpc.IsConnected;

    public bool IsBridgeConnected => _bridge.IsConnected;

    public string ConnectionMode => (_rpc.IsConnected && _bridge.IsConnected)
        ? "нативно + плагин"
        : _rpc.IsConnected
            ? "нативно (RPC)"
            : _bridge.IsConnected
                ? $"плагин v{PluginVersion}"
                : "отключён";

    public string PluginVersion { get; private set; } = "";

    public string DiscordVersion { get; private set; } = "";

    public bool Started { get; private set; }

    DiscordUser? _me;
    public DiscordUser? Me
    {
        get => _me;
        private set
        {
            if (_me == value) return;
            _me = value;
            ProfileChanged?.Invoke();
        }
    }

    internal event Action? ProfileChanged;

    public VoiceState Voice { get; private set; } = NoCall;

    public DateTime JoinedAt { get; private set; }

    public bool InCall => Voice.Channel is not null;

    public bool IsSpeaking(string userId) => _speaking.Contains(userId);

    /// <summary>Связь с Discord (RPC или плагин) установлена или потеряна.</summary>
    public event Action? LinkChanged;

    /// <summary>Изменился канал, состав участников или чьё-то состояние (микрофон, наушники, трансляция).</summary>
    public event Action? VoiceChanged;

    public event Action<string, bool>? SpeakingChanged;

    public event Action<VoiceMember, bool>? MemberMoved;

    public event Action<ChatMessage>? MessageReceived;

    public void Stop()
    {
        CancelDemo();
        Started = false;
        _controls.Clear();
        FiltersAvailable = true;
        var oldRpc = _rpc;
        _rpc = CreateRpcClient();
        oldRpc.Dispose();
        RetireBridge();
        PluginVersion = DiscordVersion = "";
        _bridgeVersion = null;
        _bridgeUser = null;
        JoinedAt = default;
        _rpcVoice = NoCall;
        _bridgeVoice = NoCall;
        Voice = NoCall;
        _speaking.Clear();
        Me = null;
        LinkChanged?.Invoke();
        VoiceChanged?.Invoke();
    }

    public void Start(bool usePlugin)
    {
        if (Started) return;
        _demo = false;
        Started = true;

        try { if (!_authorizationReset) _rpc.Start(); }
        catch (Exception ex) { App.Log(ex); }

        SetBridgeEnabled(usePlugin);
    }

    public void SetBridgeEnabled(bool enabled)
    {
        if (!Started || _demo || enabled == _bridgeRunning) return;

        if (enabled)
        {
            try
            {
                _bridge.Start();
                _bridgeRunning = true;
            }
            catch (Exception ex) { App.Log(ex); }
            return;
        }

        RetireBridge();
        OnBridgeUnlinked();
    }

    private void RetireBridge()
    {
        var oldBridge = _bridge;
        _bridge = CreateBridge();
        _bridgeRunning = false;
        oldBridge.Dispose();
    }

    /// <summary>
    /// Демо без Discord: выдуманный звонок с разными состояниями участников для отладки внешнего вида и скриншотов.
    /// Мост не запускается, поэтому кнопки в таком звонке ничего не делают.
    /// </summary>
    public void StartDemo(bool withMessage)
    {
        if (Started) Stop();
        _demo = true;
        const string Defaults = "https://cdn.discordapp.com/embed/avatars/";
        VoiceMember Member(string id, string name, int avatar, bool self = false, bool mute = false, bool deaf = false, bool stream = false) =>
            new(id, name, $"{Defaults}{avatar}.png", self, mute, deaf, false, false, stream, false, false, 100, false);

        Started = true;
        PluginVersion = "демо";
        Me = new DiscordUser("1", "Вы", $"{Defaults}0.png");
        JoinedAt = DateTime.UtcNow.AddMinutes(-12).AddSeconds(-34);
        Voice = new VoiceState(
            new VoiceChannel("10", "Общий голосовой", "20", "Демо-сервер", 2),
            [
                Member("2", "Маша", 1, mute: true),
                Member("3", "Дима", 2, deaf: true),
                Member("4", "Лена", 3, stream: true),
                Member("5", "Артём", 4),
                Member("1", "Вы", 0, self: true),
            ],
            false, false);
        _speaking.Add("4");
        LinkChanged?.Invoke();
        VoiceChanged?.Invoke();

        if (!withMessage) return;
        var timer = _demoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_demoTimer != timer) return;
            _demoTimer = null;
            MessageReceived?.Invoke(new ChatMessage("1", "dm", false, "30", null, "", null, true,
                new MessageAuthor("2", "Маша", $"{Defaults}1.png", false), "Привет! Идёшь в звонок? Мы уже все собрались",
                [], 0, 0, null, false, null));
        };
        timer.Start();
    }

    void CancelDemo()
    {
        _demoTimer?.Stop();
        _demoTimer = null;
        _demo = false;
    }

    bool _authorizationReset;
    internal RpcAuthorization Authorization => _authorizationReset ? RpcAuthorization.Reset : _rpc.Authorization;
    internal bool FiltersAvailable { get; private set; } = true;
    internal event Action? StatusChanged;

    internal bool ResetAuthorization()
    {
        if (_demo) return false;
        RetireRpc();
        _authorizationReset = true;
        bool cleared = _rpc.ClearAuthorization();
        StatusChanged?.Invoke();
        return cleared;
    }

    internal void RetryAuthorization()
    {
        if (_demo || !Started) return;
        RetireRpc();
        _authorizationReset = false;
        _rpc.Start();
        StatusChanged?.Invoke();
    }

    private void RetireRpc()
    {
        var old = _rpc;
        _rpc = CreateRpcClient();
        old.Dispose();
        OnRpcUnlinked();
    }

    public void Refresh()
    {
        if (_rpc.IsConnected) _rpc.RequestSnapshot();
        if (_bridge.IsConnected) _bridge.RequestSnapshot();
    }

    /// <summary>URL иконки сервера для карточки Rich Presence (только нативный RPC знает её).</summary>
    public string? GuildIconUrl(string? guildId) => _rpc.GuildIconUrl(guildId);

    void Post(Action action) => _dispatcher.BeginInvoke(() =>
    {
        try { action(); }
        catch (Exception ex) { App.Log(ex); }
    });

    // ---------- обработка нативного RPC ----------

    void OnRpcLinked(DiscordUser user)
    {
        if (Voice.Target?.Rpc != false) Me = user;
        DiscordVersion = "Native";
        LinkChanged?.Invoke();
    }

    void OnRpcUnlinked()
    {
        _rpcVoice = NoCall;
        Me = _bridgeUser;
        DiscordVersion = _bridgeVersion ?? "";
        RefreshAfterDisconnect();
    }

    void OnRpcVoice(VoiceState state)
    {
        _rpcVoice = state;
        ApplyEffectiveVoice();
    }

    void OnBridgeLinked(HelloInfo hello)
    {
        // A replacement socket can authenticate without an intervening disconnect.
        bool replacing = _bridgeVoice.Channel is not null;
        _bridgeVoice = NoCall;
        _bridgeUser = null;
        if (!_rpc.IsConnected) Me = null;
        FiltersAvailable = hello.Caps.GetValueOrDefault("rel", true) && hello.Caps.GetValueOrDefault("ugs", true);
        PluginVersion = hello.Plugin;
        _bridgeVersion = hello.Discord;
        DiscordVersion = _rpc.IsConnected ? "Native" : _bridgeVersion ?? "";
        if (replacing) ApplyEffectiveVoice();
        LinkChanged?.Invoke();
    }

    void OnBridgeUnlinked()
    {
        _bridgeVoice = NoCall;
        _bridgeUser = null;
        _bridgeVersion = null;
        FiltersAvailable = true;
        PluginVersion = "";
        if (!_rpc.IsConnected) Me = null;
        DiscordVersion = _rpc.IsConnected ? "Native" : "";
        RefreshAfterDisconnect();
    }

    void RefreshAfterDisconnect()
    {
        if (InCall || Voice != NoCall) ApplyEffectiveVoice();
        LinkChanged?.Invoke();
    }

    void OnBridgeVoice(VoiceState state)
    {
        bool? previousAfk = VoiceSelection.MatchingBridgeAfk(_rpcVoice.Channel, _bridgeVoice.Channel);
        _bridgeVoice = state;
        if (!_rpc.IsConnected || _rpcVoice.Channel is null || _rpcVoice.AwaitingRoster
            || previousAfk != VoiceSelection.MatchingBridgeAfk(_rpcVoice.Channel, state.Channel))
        {
            ApplyEffectiveVoice();
        }
    }

    bool UseRpc => VoiceSelection.UseRpc(_rpc.IsConnected, _rpcVoice, _bridge.IsConnected, _bridgeVoice);

    void ApplyEffectiveVoice()
    {
        VoiceState target = VoiceSelection.Select(_rpc.IsConnected, _rpcVoice, _bridge.IsConnected, _bridgeVoice);

        if (target.Target is { } current)
            Me = current.Rpc ? _rpc.Me : _bridgeUser;
        else Me = _rpc.IsConnected ? _rpc.Me : _bridgeUser;
        VoiceState was = Voice;
        bool sameChannel = was.Channel is { } oldChannel && target.Channel is { } newChannel && oldChannel.Id == newChannel.Id && oldChannel.GuildId == newChannel.GuildId;
        if (target.Channel is null) JoinedAt = default;
        if (target.Channel is not null && !sameChannel) JoinedAt = DateTime.UtcNow;

        _speaking.Clear();
        foreach (VoiceMember member in target.Members)
        {
            if (member.Speaking) _speaking.Add(member.Id);
        }
        Voice = target;
        ReconcileControls();

        if (sameChannel && !was.AwaitingRoster && !target.AwaitingRoster)
        {
            HashSet<string> before = [.. was.Members.Select(member => member.Id)];
            HashSet<string> now = [.. target.Members.Select(member => member.Id)];
            foreach (VoiceMember joined in target.Members.Where(member => !member.Self && !before.Contains(member.Id)))
                MemberMoved?.Invoke(joined, true);
            foreach (VoiceMember left in was.Members.Where(member => !member.Self && !now.Contains(member.Id)))
                MemberMoved?.Invoke(left, false);
        }
        VoiceChanged?.Invoke();
    }

    void OnSpeaking(bool rpc, string userId, bool on)
    {
        // Keep the inactive source current for failover and AFK-only updates.
        ref VoiceState source = ref (rpc ? ref _rpcVoice : ref _bridgeVoice);
        var previous = source;
        source = VoiceSelection.WithSpeaker(source, userId, on);
        if (!InCall || rpc != UseRpc) return;
        Voice = ReferenceEquals(previous, Voice) ? source : VoiceSelection.WithSpeaker(Voice, userId, on);
        if (on ? !_speaking.Add(userId) : !_speaking.Remove(userId)) return;
        SpeakingChanged?.Invoke(userId, on);
    }

    public void Dispose()
    {
        CancelDemo();
        Started = false;
        _controls.Clear();
        _bridge.Dispose();
        _rpc.Dispose();
    }
}
