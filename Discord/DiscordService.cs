using System.Windows.Threading;
using DynamicIsland.Discord;

namespace DynamicIsland;

/// <summary>
/// Состояние Discord для острова: гибридный контроллер, поддерживающий как нативный
/// Discord RPC (\\.\pipe\discord-ipc-0), не требующий модификаций клиента, так и
/// классический локальный WebSocket-мост для BetterDiscord / Vesktop.
/// Все события передаются в поток интерфейса (Dispatcher).
/// </summary>
sealed class DiscordService : IDisposable
{
    static readonly VoiceState NoCall = new(null, [], false, false);

    readonly Dispatcher _dispatcher;
    readonly string? _bridgeDirectory;
    DiscordBridgeServer _bridge;
    bool _bridgeRunning, _demo;
    DiscordRpcClient _rpc;
    readonly HashSet<string> _speaking = [];

    VoiceState _bridgeVoice = NoCall;
    VoiceState _rpcVoice = NoCall;

    public DiscordService(Dispatcher dispatcher, string? bridgeDirectory = null)
    {
        _dispatcher = dispatcher;
        _bridgeDirectory = bridgeDirectory;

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

        bridge.Connected += hello => PostCurrent(() => OnBridgeLinked(hello));
        bridge.Disconnected += () => PostCurrent(OnBridgeUnlinked);
        bridge.SelfChanged += user => PostCurrent(() => { if (!_rpc.IsConnected) Me = user; });
        bridge.VoiceChanged += state => PostCurrent(() => OnBridgeVoice(state));
        bridge.SpeakingChanged += (id, on) => PostCurrent(() => { if (!_rpc.IsConnected) OnSpeaking(id, on); });
        bridge.MessageReceived += message => PostCurrent(() => MessageReceived?.Invoke(message));
        return bridge;
    }

    DiscordRpcClient CreateRpcClient()
    {
        var rpc = new DiscordRpcClient();
        // Ignore queued callbacks from a client retired by Stop().
        void PostCurrent(Action action) => Post(() =>
        {
            if (ReferenceEquals(_rpc, rpc) && Started) action();
        });

        rpc.Connected += user => PostCurrent(() => OnRpcLinked(user));
        rpc.Disconnected += () => PostCurrent(OnRpcUnlinked);
        rpc.SelfChanged += user => PostCurrent(() => { if (rpc.IsConnected) Me = user; });
        rpc.VoiceChanged += state => PostCurrent(() => OnRpcVoice(state));
        rpc.SpeakingChanged += (id, on) => PostCurrent(() => { if (rpc.IsConnected) OnSpeaking(id, on); });
        rpc.MemberMoved += (member, joined) => PostCurrent(() => { if (rpc.IsConnected) MemberMoved?.Invoke(member, joined); });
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

    public DiscordUser? Me { get; private set; }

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
        Started = false;
        _demo = false;
        var oldRpc = _rpc;
        _rpc = CreateRpcClient();
        oldRpc.Dispose();
        RetireBridge();
        PluginVersion = DiscordVersion = "";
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

        try { _rpc.Start(); }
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
        DiscordVersion = _rpc.IsConnected ? "Native" : "";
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
        _demo = true;
        const string Defaults = "https://cdn.discordapp.com/embed/avatars/";
        VoiceMember Member(string id, string name, int avatar, bool self = false, bool mute = false, bool deaf = false, bool stream = false) =>
            new(id, name, $"{Defaults}{avatar}.png", self, mute, deaf, false, false, stream, false, false, 100, false);

        Started = true;
        PluginVersion = "демо";
        Me = new DiscordUser("1", "Вы", $"{Defaults}0.png");
        JoinedAt = DateTime.Now.AddMinutes(-12).AddSeconds(-34);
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
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            MessageReceived?.Invoke(new ChatMessage("1", "dm", false, "30", null, "", null, true,
                new MessageAuthor("2", "Маша", $"{Defaults}1.png", false), "Привет! Идёшь в звонок? Мы уже все собрались",
                [], 0, 0, null, false, null));
        };
        timer.Start();
    }

    public void ToggleMute()
    {
        if (!_bridge.ToggleMute() && _rpc.IsConnected) _rpc.ToggleMute();
    }

    public void ToggleDeafen()
    {
        if (!_bridge.ToggleDeafen() && _rpc.IsConnected) _rpc.ToggleDeafen();
    }

    public void Leave()
    {
        if (!_bridge.Leave() && _rpc.IsConnected) _rpc.Leave();
    }

    public void SetUserVolume(string userId, int percent)
    {
        int clamped = Math.Clamp(percent, 0, 200);
        if (!_bridge.SetUserVolume(userId, clamped) && _rpc.IsConnected) _rpc.SetUserVolume(userId, clamped);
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
        Me = user;
        DiscordVersion = "Native";
        LinkChanged?.Invoke();
    }

    void OnRpcUnlinked()
    {
        _rpcVoice = NoCall;
        if (!_bridge.IsConnected)
        {
            _speaking.Clear();
            bool wasInCall = InCall;
            Voice = NoCall;
            Me = null;
            LinkChanged?.Invoke();
            if (wasInCall) VoiceChanged?.Invoke();
        }
        else
        {
            ApplyEffectiveVoice();
            LinkChanged?.Invoke();
        }
    }

    void OnRpcVoice(VoiceState state)
    {
        _rpcVoice = state;
        ApplyEffectiveVoice();
    }

    // ---------- обработка плагина BetterDiscord ----------

    void OnBridgeLinked(HelloInfo hello)
    {
        PluginVersion = hello.Plugin;
        if (string.IsNullOrEmpty(DiscordVersion) || DiscordVersion == "Native")
        {
            DiscordVersion = hello.Discord ?? DiscordVersion;
        }
        LinkChanged?.Invoke();
    }

    void OnBridgeUnlinked()
    {
        _bridgeVoice = NoCall;
        PluginVersion = "";
        if (!_rpc.IsConnected)
        {
            _speaking.Clear();
            bool wasInCall = InCall;
            Voice = NoCall;
            Me = null;
            LinkChanged?.Invoke();
            if (wasInCall) VoiceChanged?.Invoke();
        }
        else
        {
            ApplyEffectiveVoice();
            LinkChanged?.Invoke();
        }
    }

    void OnBridgeVoice(VoiceState state)
    {
        bool? previousAfk = MatchingBridgeAfk(_rpcVoice.Channel, _bridgeVoice.Channel);
        _bridgeVoice = state;
        if (!_rpc.IsConnected || _rpcVoice.Channel is null
            || previousAfk != MatchingBridgeAfk(_rpcVoice.Channel, state.Channel))
        {
            ApplyEffectiveVoice();
        }
    }

    internal static bool? MatchingBridgeAfk(VoiceChannel? selected, VoiceChannel? bridge)
        => selected is not null && bridge is not null &&
           selected.Id == bridge.Id && selected.GuildId == bridge.GuildId ? bridge.IsAfk : null;

    void ApplyEffectiveVoice()
    {
        // Приоритет голоса: если нативный RPC в звонке, берём его; если нет, пробуем мост
        VoiceState target = (_rpc.IsConnected && _rpcVoice.Channel is not null)
            ? _rpcVoice
            : (_bridge.IsConnected && _bridgeVoice.Channel is not null)
                ? _bridgeVoice
                : (_rpc.IsConnected ? _rpcVoice : _bridgeVoice);

        if (_bridge.IsConnected && target.Channel is { } channel &&
            MatchingBridgeAfk(channel, _bridgeVoice.Channel) is { } isAfk)
            target = target with { Channel = channel with { IsAfk = isAfk } };

        VoiceState was = Voice;
        bool sameChannel = was.Channel is { } oldChannel && target.Channel is { } newChannel && oldChannel.Id == newChannel.Id;
        if (target.Channel is not null && !sameChannel) JoinedAt = DateTime.Now;

        _speaking.Clear();
        foreach (VoiceMember member in target.Members)
        {
            if (member.Speaking) _speaking.Add(member.Id);
        }
        Voice = target;

        if (sameChannel)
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

    void OnSpeaking(string userId, bool on)
    {
        if (on ? !_speaking.Add(userId) : !_speaking.Remove(userId)) return;
        SpeakingChanged?.Invoke(userId, on);
    }

    public void Dispose()
    {
        Started = false;
        _bridge.Dispose();
        _rpc.Dispose();
    }
}
