using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DynamicIsland.Discord;

/// <summary>
/// Нативный клиент локального Discord RPC (IPC через Named Pipe \\.\pipe\discord-ipc-0..9).
/// Не требует BetterDiscord, Vencord или других модификаций клиента Discord.
/// Работает с официальным клиентом Discord (включая будущую версию на Rust / Project Phoenix).
/// Использует публичный идентификатор Streamkit Overlay для доступа к событиям голосового канала.
/// </summary>
public sealed class DiscordRpcClient : IDisposable
{
    private const string StreamkitClientId = "207646673902501888";
    private static readonly string[] RequiredScopes = ["rpc", "rpc.voice.read", "rpc.voice.write"];
    private const string TokenBrokerUrl = "https://streamkit.discord.com/overlay/token";

    private static readonly VoiceState EmptyVoiceState = new(null, [], false, false);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    private readonly RpcTokenCache _tokens;
    private volatile RpcAuthorization _authorization;
    private bool _initializing;
    private volatile VoiceTarget? _target;
    internal VoiceTarget? Target => _target;
    internal RpcAuthorization Authorization => _authorization;
    internal event Action? AuthorizationChanged;
    internal bool ClearAuthorization() => _tokens.Clear();
    internal Func<string, CancellationToken, Task<string?>> ExchangeToken { get; init; } = ExchangeCodeForTokenAsync;
    private readonly CancellationTokenSource _cts = new();
    private Task? _worker;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private sealed record Pending(TaskCompletionSource<JsonElement> Completion, Action<JsonElement>? Apply);
    private readonly Dictionary<string, Pending> _pendingRequests = [];
    private volatile CancellationTokenSource? _session;
    private readonly Func<CancellationToken, Task<NamedPipeClientStream?>> _connect = ConnectToAnyPipeAsync;

    internal DiscordRpcClient(string directory, Func<CancellationToken, Task<NamedPipeClientStream?>> connect)
        : this(directory) => _connect = connect;
    private bool _awaitingRoster;
    private long _selection;
    private long _snapshot;
    private long _settings;
    private Task _subscriptions = Task.CompletedTask;
    private readonly Dictionary<string, string> _guildNames = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _guildIcons = new();
    private readonly Dictionary<string, string?> _guildAfkChannels = [];
    private readonly Dictionary<string, VoiceMember> _channelMembers = [];
    private readonly HashSet<string> _speakingUsers = [];

    private volatile NamedPipeClientStream? _pipe;
    private bool _disposed;
    private volatile bool _selfMute;
    private volatile bool _selfDeaf;
    private string? _currentChannelId;
    private string? _currentChannelName;
    private string? _currentGuildId;
    private string? _currentGuildName;
    private int _currentChannelType = 2;

    public DiscordRpcClient(string? customTokenDir = null)
    {
        string dir = customTokenDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DiscordIsland");
        Directory.CreateDirectory(dir);
        _tokens = new RpcTokenCache(Path.Combine(dir, "rpc_token.json"));
    }

    private volatile bool _connected;
    public bool IsConnected { get => _connected; private set => _connected = value; }
    public DiscordUser? Me { get; private set; }
    public VoiceState Voice { get; private set; } = EmptyVoiceState;
    public bool InCall => Voice.Channel is not null;

    public event Action<DiscordUser>? Connected;
    public event Action? Disconnected;
    public event Action<DiscordUser>? SelfChanged;
    public event Action<VoiceState>? VoiceChanged;
    public event Action<string, bool>? SpeakingChanged;
    public event Action<VoiceMember, bool>? MemberMoved;
    public event Action<string>? RawMessageReceived;

    public void Start()
    {
        if (_disposed || _cts.IsCancellationRequested || _worker is not null) return;
        var ct = _cts.Token;
        _worker = Task.Run(() => WorkerLoopAsync(ct));
    }

    public void Stop()
    {
        _cts.Cancel();
        try { Interlocked.Exchange(ref _pipe, null)?.Dispose(); } catch { }
        // The worker owns session cleanup. Do not clear its state from the UI thread.
    }

    // ---------- фоновый жизненный цикл соединения ----------

    private async Task WorkerLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeClientStream? pipe = null;
            try
            {
                pipe = await _connect(ct).ConfigureAwait(false);
                if (pipe is null)
                {
                    await Task.Delay(2500, ct).ConfigureAwait(false);
                    continue;
                }

                ct.ThrowIfCancellationRequested();
                _session = CancellationTokenSource.CreateLinkedTokenSource(ct);
                _pipe = pipe;
                await RunSessionAsync(pipe, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Log(ex);
            }
            finally
            {
                CleanupSession();
                if (pipe is not null)
                {
                    try { await pipe.DisposeAsync().ConfigureAwait(false); } catch { /* пусто */ }
                }
            }

            if (ct.IsCancellationRequested || Authorization is RpcAuthorization.Denied or RpcAuthorization.Failed) break;
            try { await Task.Delay(2000, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
        }
    }

    private static async Task<NamedPipeClientStream?> ConnectToAnyPipeAsync(CancellationToken ct)
    {
        for (int i = 0; i < 10; i++)
        {
            string pipeName = $"discord-ipc-{i}";
            var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(250);
                await pipe.ConnectAsync(timeoutCts.Token).ConfigureAwait(false);
                return pipe;
            }
            catch
            {
                pipe.Dispose();
            }
        }
        return null;
    }

    private async Task RunSessionAsync(NamedPipeClientStream pipe, CancellationToken ct)
    {
        // Отправка рукопожатия (opcode 0 = HANDSHAKE)
        var handshake = new
        {
            v = 1,
            client_id = StreamkitClientId
        };
        await SendFrameAsync(0, JsonSerializer.Serialize(handshake), ct).ConfigureAwait(false);

        // Читаем входящие кадры в цикле
        await ReadLoopAsync(pipe, ct).ConfigureAwait(false);
    }

    private void CleanupSession()
    {
        bool linked = IsConnected;
        _session?.Cancel();
        _session?.Dispose();
        _session = null;
        _subscriptions = Task.CompletedTask;
        IsConnected = false;
        _initializing = false;
        if (Authorization is not (RpcAuthorization.Failed or RpcAuthorization.Denied))
            SetAuthorization(RpcAuthorization.Waiting);
        Me = null;
        _selfMute = _selfDeaf = false;
        _pipe = null;
        ResetChannel(null, null);
        _guildNames.Clear();
        _guildIcons.Clear();
        _guildAfkChannels.Clear();
        Voice = EmptyVoiceState;

        lock (_pendingRequests)
        {
            foreach (var tcs in _pendingRequests.Values)
            {
                tcs.Completion.TrySetCanceled();
            }
            _pendingRequests.Clear();
        }

        if (linked) Disconnected?.Invoke();
    }

    // ---------- фрейминг Discord IPC (длина + opcode) ----------

    private async Task SendFrameAsync(int opcode, string json, CancellationToken ct, VoiceTarget? target = null)
    {
        NamedPipeClientStream? pipe = _pipe;
        ct.ThrowIfCancellationRequested();
        if (pipe is null || !pipe.IsConnected) throw new IOException("Discord IPC disconnected");

        byte[] payload = Encoding.UTF8.GetBytes(json);
        byte[] buffer = new byte[8 + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(0, 4), opcode);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(4, 4), payload.Length);
        payload.CopyTo(buffer.AsSpan(8));

        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (target is not null && (!ReferenceEquals(target, _target) || !ReferenceEquals(pipe, _pipe)))
                throw new OperationCanceledException("Discord call changed");
            await pipe.WriteAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            await pipe.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task<JsonElement?> SendCommandAsync(string cmd, object? args = null, CancellationToken ct = default, Action<JsonElement>? apply = null,
        TimeSpan? timeout = null, VoiceTarget? target = null)
    {
        if (_cts.IsCancellationRequested || ct.IsCancellationRequested || _pipe is null) return null;
        string nonce = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_pendingRequests)
        {
            _pendingRequests[nonce] = new(tcs, apply);
        }

        var req = new JsonObject
        {
            ["cmd"] = cmd,
            ["nonce"] = nonce
        };

        if (args is not null)
        {
            req["args"] = JsonSerializer.SerializeToNode(args);
        }

        try
        {
            await SendFrameAsync(1, req.ToJsonString(), ct, target).ConfigureAwait(false);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
            timeoutCts.CancelAfter(timeout ?? TimeSpan.FromSeconds(15));
            using (timeoutCts.Token.Register(() => tcs.TrySetCanceled()))
            {
                return await tcs.Task.ConfigureAwait(false);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            lock (_pendingRequests)
            {
                _pendingRequests.Remove(nonce);
            }
        }
    }

    private async Task ReadLoopAsync(NamedPipeClientStream pipe, CancellationToken ct)
    {
        byte[] header = new byte[8];
        while (!ct.IsCancellationRequested && pipe.IsConnected)
        {
            await ReadExactBytesAsync(pipe, header, ct).ConfigureAwait(false);
            int opcode = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
            int length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));

            if (length < 0 || length > 16_000_000)
            {
                throw new InvalidDataException($"Некорректная длина кадра IPC: {length}");
            }

            byte[] payload = new byte[length];
            await ReadExactBytesAsync(pipe, payload, ct).ConfigureAwait(false);
            string json = Encoding.UTF8.GetString(payload);

            // Dispatch and apply query results in wire order. Never await another
            // RPC response on this reader: the next frame may be that response.
            HandleIncomingJson(opcode, json);
        }
    }

    private static async Task ReadExactBytesAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int readTotal = 0;
        while (readTotal < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(readTotal, buffer.Length - readTotal), ct).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException("Соединение с Discord IPC разорвано");
            readTotal += read;
        }
    }

    // ---------- обработка сообщений Discord ----------

    private void HandleIncomingJson(int opcode, string json)
    {
        try
        {
            RawMessageReceived?.Invoke(json);

            using var doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            if (root.TryGetProperty("nonce", out JsonElement nonceElem) && nonceElem.ValueKind == JsonValueKind.String)
            {
                string? nonce = nonceElem.GetString();
                if (!string.IsNullOrEmpty(nonce))
                {
                    Pending? request;
                    lock (_pendingRequests) _pendingRequests.Remove(nonce, out request);
                    if (request is not null && !request.Completion.Task.IsCompleted)
                    {
                        try
                        {
                            request.Apply?.Invoke(root);
                            request.Completion.TrySetResult(root.Clone());
                        }
                        catch (Exception ex)
                        {
                            request.Completion.TrySetException(ex);
                            throw;
                        }
                    }
                }
            }

            string? cmd = root.TryGetProperty("cmd", out JsonElement cElem) ? cElem.GetString() : null;
            string? evt = root.TryGetProperty("evt", out JsonElement eElem) ? eElem.GetString() : null;

            if (evt == "READY")
            {
                HandleReadyEvent(root);
                return;
            }

            if (cmd == "DISPATCH")
            {
                HandleDispatchEvent(evt, root);
            }
        }
        catch (Exception ex)
        {
            Log(ex);
        }
    }

    private void HandleReadyEvent(JsonElement root)
    {
        if (_initializing) return;
        _initializing = true;
        if (root.TryGetProperty("data", out JsonElement data) && data.TryGetProperty("user", out JsonElement userElem))
        {
            string id = userElem.GetProperty("id").GetString() ?? "";
            string name = userElem.TryGetProperty("global_name", out var gn) && gn.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(gn.GetString())
                ? gn.GetString()!
                : userElem.GetProperty("username").GetString() ?? "Discord";
            string? avatarHash = userElem.TryGetProperty("avatar", out var av) && av.ValueKind == JsonValueKind.String ? av.GetString() : null;
            Me = new DiscordUser(id, name, AvatarUrl(id, avatarHash));
            SelfChanged?.Invoke(Me);
        }

        if (_session is { } session)
        {
            var ct = session.Token;
            _ = Task.Run(() => AuthenticateAndInitAsync(ct), ct);
        }
    }

    private void SetAuthorization(RpcAuthorization value)
    {
        if (_authorization == value) return;
        _authorization = value;
        AuthorizationChanged?.Invoke();
    }

    private async Task AuthenticateAndInitAsync(CancellationToken ct)
    {
        try
        {
            string? token = _tokens.Load(ct);
            if (string.IsNullOrEmpty(token) || !await TryAuthenticateWithTokenAsync(token, ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                SetAuthorization(RpcAuthorization.Authorizing);
                var response = await SendCommandAsync("AUTHORIZE", new
                {
                    client_id = StreamkitClientId, scopes = RequiredScopes
                }, ct, timeout: TimeSpan.FromMinutes(3)).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (response is not { } root || !root.TryGetProperty("data", out var data) ||
                    data.ValueKind != JsonValueKind.Object || ReadString(data, "code") is not { Length: > 0 } code)
                {
                    // A declined prompt must never cause a new automatic prompt.
                    SetAuthorization(response is { } reply && ReadString(reply, "evt") == "ERROR"
                        ? RpcAuthorization.Denied : RpcAuthorization.Failed);
                    return;
                }
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    if (attempt > 0)
                    {
                        SetAuthorization(RpcAuthorization.Retrying);
                        await Task.Delay(TimeSpan.FromSeconds(attempt), ct).ConfigureAwait(false);
                    }
                    token = await ExchangeToken(code, ct).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(token)) break;
                }
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(token) || !await TryAuthenticateWithTokenAsync(token, ct).ConfigureAwait(false))
                {
                    ct.ThrowIfCancellationRequested();
                    SetAuthorization(RpcAuthorization.Failed);
                    return;
                }
                if (!_tokens.Save(token, ct)) Log(new IOException("Could not save the protected Discord RPC authorization"));
            }
            await ChangeSubscriptionAsync("SUBSCRIBE", "VOICE_CHANNEL_SELECT", null, ct).ConfigureAwait(false);
            await ChangeSubscriptionAsync("SUBSCRIBE", "VOICE_SETTINGS_UPDATE", null, ct).ConfigureAwait(false);
            await QueryVoiceSettingsAsync(ct).ConfigureAwait(false);
            await QueryCurrentVoiceChannelAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested) return;
            SetAuthorization(RpcAuthorization.Failed);
            Log(ex);
        }
    }

    private async Task<bool> TryAuthenticateWithTokenAsync(string token, CancellationToken ct)
    {
        bool authenticated = false;
        await SendCommandAsync("AUTHENTICATE", new { access_token = token }, ct, root =>
        {
            if (!root.TryGetProperty("data", out var data) || !data.TryGetProperty("user", out var userElem)) return;
            string id = userElem.GetProperty("id").GetString() ?? "";
            string name = userElem.TryGetProperty("global_name", out var gn) && gn.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(gn.GetString())
                ? gn.GetString()!
                : userElem.GetProperty("username").GetString() ?? "Discord";
            string? avatarHash = userElem.TryGetProperty("avatar", out var av) && av.ValueKind == JsonValueKind.String ? av.GetString() : null;
            Me = new DiscordUser(id, name, AvatarUrl(id, avatarHash));
            SelfChanged?.Invoke(Me);
            authenticated = IsConnected = true;
            SetAuthorization(RpcAuthorization.Connected);
            Connected?.Invoke(Me);
        }).ConfigureAwait(false);
        return authenticated;
    }

    private static async Task<string?> ExchangeCodeForTokenAsync(string code, CancellationToken ct)
    {
        try
        {
            using var content = new StringContent(
                JsonSerializer.Serialize(new { code }), Encoding.UTF8, "application/json");
            using var resp = await Http.PostAsync(TokenBrokerUrl, content, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                if ((int)resp.StatusCode is >= 400 and < 500 and not 408 and not 429)
                    throw new InvalidOperationException("Discord rejected the authorization code");
                return null;
            }

            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("access_token", out var tok) ? tok.GetString() : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    private Task ChangeSubscriptionAsync(string command, string eventName, object? args, CancellationToken ct)
    {
        var req = new JsonObject
        {
            ["cmd"] = command,
            ["evt"] = eventName,
            ["nonce"] = Guid.NewGuid().ToString("N")
        };
        if (args is not null) req["args"] = JsonSerializer.SerializeToNode(args);
        return SendFrameAsync(1, req.ToJsonString(), ct);
    }

    private void HandleDispatchEvent(string? evt, JsonElement root)
    {
        if (!root.TryGetProperty("data", out JsonElement data)) return;

        if (evt != "VOICE_CHANNEL_SELECT" && evt != "VOICE_SETTINGS_UPDATE" &&
            (_currentChannelId is null || (data.TryGetProperty("channel_id", out var source)
                && source.ValueKind == JsonValueKind.String && source.GetString() != _currentChannelId))) return;

        switch (evt)
        {
            case "VOICE_SETTINGS_UPDATE":
                Interlocked.Increment(ref _settings);
                UpdateVoiceSettings(data);
                break;

            case "VOICE_CHANNEL_SELECT":
                HandleVoiceChannelSelect(data);
                break;

            case "VOICE_STATE_CREATE":
            case "VOICE_STATE_UPDATE":
                HandleVoiceStateUpsert(data);
                break;

            case "VOICE_STATE_DELETE":
                HandleVoiceStateDelete(data);
                break;

            case "SPEAKING_START":
            case "SPEAKING_STOP":
                if (!data.TryGetProperty("user_id", out var userId)) return;
                string id = userId.ToString();
                bool speaking = evt == "SPEAKING_START";
                if (id.Length > 0 && (speaking ? _speakingUsers.Add(id) : _speakingUsers.Remove(id)))
                    SpeakingChanged?.Invoke(id, speaking);
                break;
        }
    }

    private void UpdateVoiceSettings(JsonElement data)
    {
        if (data.TryGetProperty("mute", out var m)) _selfMute = m.GetBoolean();
        if (data.TryGetProperty("deaf", out var d)) _selfDeaf = d.GetBoolean();
        BroadcastVoiceState();
    }

    private Task QueryVoiceSettingsAsync(CancellationToken ct)
    {
        long version = Interlocked.Increment(ref _settings);
        return SendCommandAsync("GET_VOICE_SETTINGS", ct: ct, apply: root =>
        {
            if (version == Volatile.Read(ref _settings) && root.TryGetProperty("data", out var data))
                UpdateVoiceSettings(data);
        });
    }

    private static string? ReadString(JsonElement data, string key) =>
        data.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private void ResetChannel(string? channel, string? guild)
    {
        Interlocked.Increment(ref _selection);
        _target = null;
        _awaitingRoster = channel is not null;
        _currentChannelId = channel;
        _currentChannelName = null;
        _currentChannelType = 2;
        _currentGuildId = guild;
        _currentGuildName = guild is null ? null : _guildNames.GetValueOrDefault(guild);
        _channelMembers.Clear();
        _speakingUsers.Clear();
    }

    private void SelectChannel(string? id, string? guild)
    {
        var old = _currentChannelId;
        ResetChannel(id, guild);
        if (_session is { } session)
            _subscriptions = SwitchSubscriptionsAsync(_subscriptions, old, id, session.Token);
    }

    private static readonly string[] ChannelEvents =
        ["VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE", "SPEAKING_START", "SPEAKING_STOP"];

    private async Task SwitchSubscriptionsAsync(Task previous, string? old, string? next, CancellationToken ct)
    {
        try
        {
            await previous.ConfigureAwait(false);
            if (old is not null)
                foreach (string evt in ChannelEvents)
                    await ChangeSubscriptionAsync("UNSUBSCRIBE", evt, new { channel_id = old }, ct).ConfigureAwait(false);
            if (next is not null)
                foreach (string evt in ChannelEvents)
                    await ChangeSubscriptionAsync("SUBSCRIBE", evt, new { channel_id = next }, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { Log(ex); }
    }

    private void HandleVoiceChannelSelect(JsonElement data)
    {
        string? id = ReadString(data, "channel_id");
        if (id == _currentChannelId)
        {
            if (_awaitingRoster && _session is { } current) _ = QueryCurrentVoiceChannelAsync(current.Token, id);
            return;
        }
        SelectChannel(id, id is null ? null : ReadString(data, "guild_id"));
        BroadcastVoiceState();
        if (id is not null && _session is { } session) _ = QueryCurrentVoiceChannelAsync(session.Token, id);
    }

    private async Task QueryCurrentVoiceChannelAsync(CancellationToken ct, string? expected = null)
    {
        if (ct.IsCancellationRequested) return;
        long selection = Volatile.Read(ref _selection);
        long request = Interlocked.Increment(ref _snapshot);
        bool Current() => !ct.IsCancellationRequested && selection == Volatile.Read(ref _selection)
            && request == Volatile.Read(ref _snapshot);
        for (int attempt = 0; attempt < 4 && Current(); attempt++)
        {
            if (attempt > 0)
            {
                try { await Task.Delay(TimeSpan.FromMilliseconds(350 * attempt), ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
                if (!Current()) return;
            }
            bool applied = false;
            await SendCommandAsync("GET_SELECTED_VOICE_CHANNEL", ct: ct, timeout: TimeSpan.FromSeconds(2), apply: root =>
            {
                if (!Current() || ReadString(root, "evt") == "ERROR" || !root.TryGetProperty("data", out var data)) return;
                if (data.ValueKind == JsonValueKind.Null && expected is null)
                {
                    SelectChannel(null, null);
                    BroadcastVoiceState();
                }
                else if (data.ValueKind == JsonValueKind.Object && ReadString(data, "id") is { Length: > 0 } id
                    && (expected is null || expected == id) &&
                    data.TryGetProperty("voice_states", out var members) && members.ValueKind == JsonValueKind.Array)
                    ParseChannelSnapshot(data);
                else return;
                applied = true;
            }).ConfigureAwait(false);
            if (applied) return;
        }
    }

    private void LoadGuild(string guildId, CancellationToken ct)
    {
        if (_guildNames.ContainsKey(guildId)) return;
        _ = SendCommandAsync("GET_GUILD", new { guild_id = guildId }, ct, root =>
        {
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return;
            if (ReadString(data, "name") is { } name) _guildNames[guildId] = name;
            if (ReadString(data, "icon_url") is { } icon) _guildIcons[guildId] = icon;
            if (data.TryGetProperty("afk_channel_id", out _)) _guildAfkChannels[guildId] = ReadString(data, "afk_channel_id");
            if (_currentGuildId != guildId) return;
            _currentGuildName = _guildNames.GetValueOrDefault(guildId);
            BroadcastVoiceState();
        });
    }

    public string? GuildIconUrl(string? guildId) =>
        !string.IsNullOrEmpty(guildId) && _guildIcons.TryGetValue(guildId, out string? url) && url.Length > 0 ? url : null;

    private void ParseChannelSnapshot(JsonElement data)
    {
        if (ReadString(data, "id") is not { Length: > 0 } id) return;
        string? guild = ReadString(data, "guild_id");
        if (id != _currentChannelId) SelectChannel(id, guild);
        _currentChannelName = ReadString(data, "name") ?? "";
        _currentChannelType = data.TryGetProperty("type", out var t) ? t.GetInt32() : 2;
        _currentGuildId = guild;
        _currentGuildName = guild is null ? null : _guildNames.GetValueOrDefault(guild);

        _channelMembers.Clear();
        if (data.TryGetProperty("voice_states", out var states) && states.ValueKind == JsonValueKind.Array)
        {
            foreach (var state in states.EnumerateArray())
                if (ParseVoiceMember(state) is { } member) _channelMembers[member.Id] = member;
        }
        _awaitingRoster = false;
        _speakingUsers.IntersectWith(_channelMembers.Keys);
        BroadcastVoiceState();
        if (guild is not null && _session is { } session) LoadGuild(guild, session.Token);
    }

    private void HandleVoiceStateUpsert(JsonElement data)
    {
        var member = ParseVoiceMember(data);
        if (member is null) return;

        bool isNew = !_channelMembers.ContainsKey(member.Id);
        _channelMembers[member.Id] = member;
        BroadcastVoiceState();

        if (isNew && !member.Self)
        {
            MemberMoved?.Invoke(member, true);
        }
    }

    private void HandleVoiceStateDelete(JsonElement data)
    {
        string? userId = null;
        if (data.TryGetProperty("user", out var u) && u.TryGetProperty("id", out var uid))
        {
            userId = uid.GetString();
        }
        else if (data.TryGetProperty("user_id", out var uid2))
        {
            userId = uid2.GetString();
        }

        if (!string.IsNullOrEmpty(userId) && _channelMembers.Remove(userId, out var removed))
        {
            _speakingUsers.Remove(userId);
            BroadcastVoiceState();
            if (!removed.Self)
            {
                MemberMoved?.Invoke(removed, false);
            }
        }
    }

    private VoiceMember? ParseVoiceMember(JsonElement el)
    {
        if (!el.TryGetProperty("user", out var userElem)) return null;

        string id = userElem.GetProperty("id").GetString() ?? "";
        string? avatarHash = userElem.TryGetProperty("avatar", out var av) && av.ValueKind == JsonValueKind.String ? av.GetString() : null;
        string? nick = el.TryGetProperty("nick", out var nk) && nk.ValueKind == JsonValueKind.String ? nk.GetString() : null;
        string username = userElem.TryGetProperty("global_name", out var gn) && gn.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(gn.GetString())
            ? gn.GetString()!
            : userElem.GetProperty("username").GetString() ?? "user";

        string displayName = !string.IsNullOrEmpty(nick) ? nick : username;
        bool isSelf = Me is not null && Me.Id == id;

        JsonElement vs = el.TryGetProperty("voice_state", out var vsObj) ? vsObj : el;

        bool selfMute = vs.TryGetProperty("self_mute", out var sm) && sm.GetBoolean();
        bool selfDeaf = vs.TryGetProperty("self_deaf", out var sd) && sd.GetBoolean();
        bool mute = vs.TryGetProperty("mute", out var m) && m.GetBoolean();
        bool deaf = vs.TryGetProperty("deaf", out var d) && d.GetBoolean();
        bool stream = vs.TryGetProperty("self_stream", out var st) && st.GetBoolean();
        bool video = vs.TryGetProperty("self_video", out var sv) && sv.GetBoolean();

        double? volume = el.TryGetProperty("volume", out var vol) && vol.ValueKind == JsonValueKind.Number
            ? vol.GetDouble()
            : null;

        bool localMute = el.TryGetProperty("mute", out var lm) && lm.GetBoolean();
        bool isSpeaking = _speakingUsers.Contains(id);

        if (isSelf)
        {
            _selfMute = selfMute;
            _selfDeaf = selfDeaf;
        }

        return new VoiceMember(
            id,
            displayName,
            AvatarUrl(id, avatarHash),
            isSelf,
            selfMute,
            selfDeaf,
            mute,
            deaf,
            stream,
            video,
            isSpeaking,
            volume,
            localMute
        );
    }

    private void BroadcastVoiceState()
    {
        VoiceChannel? ch = null;
        if (!string.IsNullOrEmpty(_currentChannelId))
        {
            ch = new VoiceChannel(
                _currentChannelId,
                _currentChannelName ?? "",
                _currentGuildId,
                _currentGuildName,
                _currentChannelType,
                _currentGuildId is { } guildId && _guildAfkChannels.TryGetValue(guildId, out var afkId)
                    ? _currentChannelId == afkId : null
            );
        }

        var members = _channelMembers.Values.Select(member =>
        {
            bool speaking = _speakingUsers.Contains(member.Id);
            return member.Speaking == speaking ? member : member with { Speaking = speaking };
        }).OrderByDescending(m => m.Self).ToList();
        if (ch is null || Me is null) _target = null;
        else if (_target is not { } current || current.ChannelId != ch.Id ||
            current.GuildId != ch.GuildId || current.AccountId != Me.Id)
            _target = new VoiceTarget(true, Me.Id, ch.Id, ch.GuildId);
        Voice = new VoiceState(ch, members, _selfMute, _selfDeaf) { AwaitingRoster = _awaitingRoster, Target = _target };
        VoiceChanged?.Invoke(Voice);
    }

    private static string AvatarUrl(string userId, string? hash)
    {
        if (!string.IsNullOrEmpty(hash))
        {
            return $"https://cdn.discordapp.com/avatars/{userId}/{hash}.png?size=128";
        }
        int index = 0;
        if (ulong.TryParse(userId, out ulong num))
        {
            index = (int)((num >> 22) % 6);
        }
        return $"https://cdn.discordapp.com/embed/avatars/{index}.png";
    }

    // ---------- команды управления голосом ----------

    internal async Task<bool?> ControlAsync(VoiceTarget target, VoiceControl action)
    {
        if (!ReferenceEquals(target, _target) || _session is not { } session) return null;
        CancellationToken ct;
        try { ct = session.Token; }
        catch (ObjectDisposedException) { return null; }
        (string command, object args) = action.Name switch
        {
            "setMute" => ("SET_VOICE_SETTINGS", (object)new { mute = action.Value }),
            "setDeaf" => ("SET_VOICE_SETTINGS", new { deaf = action.Value }),
            "setVolume" => ("SET_USER_VOICE_SETTINGS", new { user_id = action.UserId, volume = action.Volume }),
            "leave" => ("SELECT_VOICE_CHANNEL", new { channel_id = (string?)null }),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        var reply = await SendCommandAsync(command, args, ct, timeout: TimeSpan.FromSeconds(2),
            target: target).ConfigureAwait(false);
        return reply is { } response ? ReadString(response, "evt") != "ERROR" : null;
    }

    public bool ToggleMute()
    {
        return SetMute(!_selfMute);
    }

    public bool ToggleDeafen()
    {
        return SetDeafen(!_selfDeaf);
    }

    public bool SetMute(bool value)
    {
        _ = SendCommandAsync("SET_VOICE_SETTINGS", new { mute = value });
        return true;
    }

    public bool SetDeafen(bool value)
    {
        _ = SendCommandAsync("SET_VOICE_SETTINGS", new { deaf = value });
        return true;
    }

    public bool Leave()
    {
        _ = SendCommandAsync("SELECT_VOICE_CHANNEL", new { channel_id = (string?)null });
        return true;
    }

    public bool SetUserVolume(string userId, int percent)
    {
        _ = SendCommandAsync("SET_USER_VOICE_SETTINGS", new
        {
            user_id = userId,
            volume = Math.Clamp(percent, 0, 200)
        });
        return true;
    }

    public bool RequestSnapshot()
    {
        if (!IsConnected || _session is not { } session) return false;
        CancellationToken ct;
        try { ct = session.Token; }
        catch (ObjectDisposedException) { return false; }
        _ = QueryVoiceSettingsAsync(ct);
        _ = QueryCurrentVoiceChannelAsync(ct, Voice.AwaitingRoster ? Voice.Channel?.Id : null);
        return true;
    }

    private static void Log(Exception ex)
    {
        try
        {
            string path = Path.Combine(Path.GetTempPath(), "DiscordIsland.log");
            File.AppendAllText(path, $"[{DateTime.UtcNow:O}] [RPC] {ex}\n");
        }
        catch { /* пусто */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // Detached frame handlers can still finish using managed synchronization objects.
        Stop();
    }
}
