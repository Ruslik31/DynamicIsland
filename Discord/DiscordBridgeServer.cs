using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DynamicIsland.Discord;

/// <summary>
/// Локальный WebSocket-сервер, к которому подключается плагин DiscordIslandBridge внутри Discord.
/// Слушает только 127.0.0.1, принимает только запросы со страниц Discord (Origin) и только с общим
/// секретом из %APPDATA%\DiscordIsland\bridge.json. Без сторонних пакетов.
/// </summary>
public sealed class DiscordBridgeServer : IDisposable
{
    public const int PreferredPort = 47615;
    private const int MaxMessage = 2_000_000;

    private static readonly string[] AllowedOrigins =
    {
        "https://discord.com", "https://canary.discord.com", "https://ptb.discord.com",
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _configPath;
    private Run? _run;
    private bool _disposed;
    private readonly object _gate = new();
    private Connection? _active;

    private sealed class Run(HttpListener listener)
    {
        public HttpListener Listener { get; } = listener;
        public CancellationTokenSource Cancellation { get; } = new();
        public string TokenText { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        public CancellationToken StopToken => Cancellation.Token;
    }

    private sealed class Connection
    {
        public required WebSocket Socket { get; init; }
        public required CancellationToken StopToken { get; init; }
        public string? AccountId;
        public VoiceTarget? Target;
        public IReadOnlyDictionary<string, bool>? Caps;
        public readonly SemaphoreSlim SendLock = new(1, 1);
    }

    public int Port { get; private set; }
    public bool IsConnected { get { lock (_gate) return _active is not null; } }

    internal VoiceTarget? Target { get { lock (_gate) return _active?.Target; } }
    internal event Action<bool>? FiltersChanged;
    public event Action<HelloInfo>? Connected;
    public event Action? Disconnected;
    public event Action<DiscordUser>? SelfChanged;
    public event Action<VoiceState>? VoiceChanged;
    public event Action<string, bool>? SpeakingChanged;
    public event Action<ChatMessage>? MessageReceived;
    public event Action<JsonNode>? DebugReceived;
    public event Action<JsonNode>? AckReceived;

    public DiscordBridgeServer(string? directory = null)
    {
        var dir = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DiscordIsland");
        Directory.CreateDirectory(dir);
        _configPath = Path.Combine(dir, "bridge.json");
    }

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_run is not null) return;
            var listener = Listen(PreferredPort);
            int port = PreferredPort;
            if (listener is null) (listener, port) = ListenOnFreePort();
            var run = new Run(listener);
            try
            {
                var cfg = JsonSerializer.Serialize(new { port, token = run.TokenText, pid = Environment.ProcessId });
                File.WriteAllText(_configPath, cfg, new UTF8Encoding(false));
            }
            catch
            {
                listener.Close();
                run.Cancellation.Dispose();
                throw;
            }
            _run = run;
            Port = port;
            _ = Task.Run(() => AcceptLoop(run));
        }
    }

    private static HttpListener? Listen(int port)
    {
        // после неудачного Start() HttpListener уничтожается, поэтому на каждую попытку новый
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        try { listener.Start(); }
        catch (HttpListenerException) { listener.Close(); return null; }
        return listener;
    }

    private static (HttpListener Listener, int Port) ListenOnFreePort()
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            if (Listen(port) is { } listener) return (listener, port);
        }
        throw new InvalidOperationException("Не удалось занять локальный порт для моста Discord.");
    }

    // ---------- команды плагину ----------

    public bool ToggleMute() => Command("toggleMute");
    public bool ToggleDeafen() => Command("toggleDeaf");
    public bool Leave() => Command("leave");
    public bool SetMute(bool value) => Command("setMute", ("value", value));
    public bool SetDeafen(bool value) => Command("setDeaf", ("value", value));
    public bool SetUserVolume(string userId, int percent) => Command("setVolume", ("userId", userId), ("volume", percent));
    public bool RequestSnapshot() => Command("snapshot");
    public bool Sniff(bool on, string? pattern = null) => Command("sniff", ("on", on), ("pattern", pattern));

    internal bool Supports(VoiceTarget call, VoiceControl action)
    {
        lock (_gate)
            return _active is { Caps: { } caps } connection && ReferenceEquals(connection.Target, call)
                && caps.GetValueOrDefault("scopedControls") && caps.GetValueOrDefault(action.Capability)
                && (action.Capability != "mediaActions" || caps.GetValueOrDefault("media"));
    }

    internal bool Control(VoiceTarget call, VoiceControl action, string id)
    {
        lock (_gate)
        {
            if (!Supports(call, action)) return false;
            var frame = JsonSerializer.Serialize(new
            {
                c = action.Name, id, call.AccountId, call.ChannelId, action.Value, action.UserId, action.Volume
            }, Json);
            return Send(frame, call);
        }
    }

    private bool Command(string name, params (string Key, object? Value)[] args)
    {
        var obj = new JsonObject { ["c"] = name, ["id"] = Guid.NewGuid().ToString("N")[..8] };
        foreach (var (key, value) in args) obj[key] = JsonValue.Create(value);
        return Send(obj.ToJsonString());
    }

    private bool Send(string json, VoiceTarget? target = null)
    {
        Connection? c;
        lock (_gate) c = _active;
        if (c is null || c.Socket.State != WebSocketState.Open) return false;
        _ = SendAsync(c, json, target);
        return true;
    }

    private async Task SendAsync(Connection c, string json, VoiceTarget? target = null)
    {
        try
        {
            await c.SendLock.WaitAsync(c.StopToken);
            try
            {
                if (target is not null && !ReferenceEquals(Target, target)) return;
                await c.Socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, c.StopToken);
            }
            finally { c.SendLock.Release(); }
        }
        catch { /* соединение закрылось, Serve это заметит */ }
    }

    // ---------- приём ----------

    private async Task AcceptLoop(Run run)
    {
        while (!run.StopToken.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await run.Listener.GetContextAsync(); }
            catch { return; }
            _ = Task.Run(() => Accept(ctx, run));
        }
    }

    private async Task Accept(HttpListenerContext ctx, Run run)
    {
        try
        {
            if (run.StopToken.IsCancellationRequested) { ctx.Response.Abort(); return; }
            var origin = ctx.Request.Headers["Origin"];
            if (!ctx.Request.IsWebSocketRequest || origin is null || !AllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase))
            {
                ctx.Response.StatusCode = 403;
                ctx.Response.Close();
                return;
            }
            var wsCtx = await ctx.AcceptWebSocketAsync(null);
            await Serve(wsCtx.WebSocket, run);
        }
        catch
        {
            try { ctx.Response.Abort(); } catch { /* уже закрыт */ }
        }
    }

    private async Task Serve(WebSocket ws, Run run)
    {
        var conn = new Connection { Socket = ws, StopToken = run.StopToken };
        var authed = false;
        try
        {
            var buffer = new byte[16 * 1024];
            using var hello = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var helloLinked = CancellationTokenSource.CreateLinkedTokenSource(conn.StopToken, hello.Token);
            using var message = new MemoryStream();

            while (!conn.StopToken.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                message.SetLength(0);
                WebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(buffer, authed ? conn.StopToken : helloLinked.Token);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    message.Write(buffer, 0, r.Count);
                    if (message.Length > MaxMessage) return;
                } while (!r.EndOfMessage);

                if (r.MessageType != WebSocketMessageType.Text) continue;
                var text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);

                if (!authed)
                {
                    if (!TryHello(text, conn, run)) return;
                    authed = true;
                    continue;
                }
                lock (_gate)
                {
                    if (!ReferenceEquals(_run, run) || !ReferenceEquals(_active, conn)) return;
                    Handle(text, conn);
                }
            }
        }
        catch { /* сокет закрыт или таймаут приветствия */ }
        finally
        {
            try { ws.Abort(); } catch { /* уже закрыт */ }
            ws.Dispose();
            lock (_gate)
            {
                if (ReferenceEquals(_run, run) && ReferenceEquals(_active, conn))
                {
                    _active = null;
                    Disconnected?.Invoke();
                }
            }
        }
    }

    private bool TryHello(string text, Connection conn, Run run)
    {
        try
        {
            var node = JsonNode.Parse(text);
            if (node?["t"]?.GetValue<string>() != "hello") return false;
            var given = node["token"]?.GetValue<string>() ?? "";
            if (given.Length != run.TokenText.Length ||
                !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(given), Encoding.ASCII.GetBytes(run.TokenText)))
                return false;

            var caps = node["caps"]?.Deserialize<Dictionary<string, bool>>(Json) ?? new();
            var info = new HelloInfo(node["plugin"]?.GetValue<string>() ?? "?", node["discord"]?.GetValue<string>(), caps);
            lock (_gate)
            {
                if (!ReferenceEquals(_run, run)) return false;
                var old = _active;
                conn.Caps = caps;
                _active = conn;
                try { old?.Socket.Abort(); } catch { /* уже закрыт */ }
                _ = SendAsync(conn, "{\"t\":\"welcome\"}");
                Connected?.Invoke(info);
                return true;
            }
        }
        catch { return false; }
    }

    private void Handle(string text, Connection conn)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(text); } catch { return; }
        if (node is null) return;
        try
        {
            switch (node["t"]?.GetValue<string>())
            {
                case "self":
                    if (node["user"].Deserialize<DiscordUser>(Json) is { Id.Length: > 0, Name: not null } user)
                    {
                        if (conn.AccountId != user.Id) conn.Target = null;
                        conn.AccountId = user.Id;
                        SelfChanged?.Invoke(user);
                    }
                    break;
                case "voice":
                    if (node.Deserialize<VoiceState>(Json) is { Members: not null } state &&
                        (state.Channel is null or { Id.Length: > 0, Name: not null }) &&
                        state.Members.All(m => m is { Id.Length: > 0, Name: not null }))
                    {
                        if (state.Channel is not { } ch || conn.AccountId is not { } actor ||
                            (node.AsObject().ContainsKey("accountId") && node["accountId"]?.GetValue<string>() != actor) ||
                            state.Members.Any(m => m.Self && m.Id != actor))
                            conn.Target = null;
                        else if (conn.Target is not { } old || old.ChannelId != ch.Id || old.GuildId != ch.GuildId)
                            conn.Target = new VoiceTarget(false, actor, ch.Id, ch.GuildId);
                        VoiceChanged?.Invoke(state with { Target = conn.Target });
                    }
                    break;
                case "speaking": SpeakingChanged?.Invoke(node["userId"]!.GetValue<string>(), node["speaking"]!.GetValue<bool>()); break;
                case "message":
                    if (node.Deserialize<ChatMessage>(Json) is
                        { Author.Name: not null, ChannelId.Length: > 0, ChannelName: not null, Text: not null,
                          Attachments: not null } message && message.Attachments.All(a => a is not null))
                        MessageReceived?.Invoke(message);
                    break;
                case "filters": FiltersChanged?.Invoke(node["available"]!.GetValue<bool>()); break;
                case "dbg": DebugReceived?.Invoke(node); break;
                case "ack": AckReceived?.Invoke(node); break;
            }
        }
        catch (Exception e)
        {
            DebugReceived?.Invoke(new JsonObject { ["error"] = "parse: " + e.Message });
        }
    }

    public void Stop()
    {
        lock (_gate) StopCore(notify: true);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            StopCore(notify: false);
        }
    }

    private void StopCore(bool notify)
    {
        var run = _run;
        if (run is null) return;
        var active = _active;
        _run = null;
        _active = null;
        try { run.Cancellation.Cancel(); } catch { }
        try { run.Listener.Close(); } catch { }
        try { active?.Socket.Abort(); } catch { }
        try { File.Delete(_configPath); } catch { }
        if (notify) Disconnected?.Invoke();
    }
}
