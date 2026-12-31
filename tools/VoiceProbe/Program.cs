using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Net.WebSockets;
using System.Text.Json;
using System.Windows.Threading;
using DynamicIsland;
using DynamicIsland.Discord;

var dispatcher = Dispatcher.CurrentDispatcher;
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(70));
var ct = timeout.Token;
var dir = Directory.CreateTempSubdirectory("island-voice-");
string pipeName = "island-test-" + Guid.NewGuid().ToString("N");
using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
async Task<NamedPipeClientStream?> Connect(CancellationToken token)
{
    var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
    await pipe.ConnectAsync(token);
    return pipe;
}

void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

void Until(Func<bool> ready)
{
    while (!ready())
    {
        ct.ThrowIfCancellationRequested();
        dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Thread.Sleep(2);
    }
}

JsonElement Receive()
{
    var header = new byte[8];
    server.ReadExactlyAsync(header, ct).AsTask().GetAwaiter().GetResult();
    var data = new byte[BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4))];
    server.ReadExactlyAsync(data, ct).AsTask().GetAwaiter().GetResult();
    return JsonSerializer.Deserialize<JsonElement>(data);
}

string Request(string command)
{
    while (true)
    {
        var frame = Receive();
        string? cmd = frame.GetProperty("cmd").GetString();
        if (cmd is "SUBSCRIBE" or "UNSUBSCRIBE") continue;
        if (cmd != command) throw new Exception($"Expected {command}, received {cmd}");
        return frame.GetProperty("nonce").GetString()!;
    }
}

void Send(object frame)
{
    byte[] data = JsonSerializer.SerializeToUtf8Bytes(frame);
    byte[] header = new byte[8];
    BinaryPrimitives.WriteInt32LittleEndian(header, 1);
    BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), data.Length);
    server.WriteAsync(header, ct).AsTask().GetAwaiter().GetResult();
    server.WriteAsync(data, ct).AsTask().GetAwaiter().GetResult();
}

void Dispatch(string evt, object data) => Send(new { cmd = "DISPATCH", evt, data });
void Reply(string nonce, object data) => Send(new { nonce, data });

try
{
    var hidden = new ChatMessage("1", "dm", false, "100", null, "", null, true,
        new MessageAuthor("333", "Test", null, false), "", [new("private.txt", "")], 0, 0, null, false, null);
    Check(MainWindow.Describe(hidden) == "Вложение" &&
        MainWindow.Describe(hidden with { Attachments = [new("private.txt", ""), new("second.txt", "")] }) == "Вложения: 2"
        && MainWindow.Describe(hidden with { AllowAttachmentName = true }) == "Вложение: private.txt",
        "preview redacts legacy and hidden attachment names and preserves visible filenames");
    var obs = new ObsService();
    var pending = new TaskCompletionSource<JsonElement?>();
    var refresh = obs.RefreshRecordAsync(_ => pending.Task);
    obs.OnRecordState("OBS_WEBSOCKET_OUTPUT_STOPPED", null);
    pending.SetResult(JsonSerializer.SerializeToElement(new { outputActive = true }));
    refresh.GetAwaiter().GetResult();
    Check(!obs.Recording && obs.Bytes == 0, "late OBS status cannot restart stopped recording");

    var tokenFile = Path.Combine(dir.FullName, "rpc_token.json");
    File.WriteAllText(tokenFile, """{"token":"test-only"}""", System.Text.Encoding.UTF8);
    var cache = new RpcTokenCache(tokenFile);
    Check(cache.Load(ct) == "test-only" && !File.ReadAllText(tokenFile).Contains("test-only") &&
        new RpcTokenCache(tokenFile).Load(ct) == "test-only", "DPAPI migration and restart with UTF-8 BOM");
    int exchanges = 0;
    using var service = new DiscordService(dispatcher, dir.FullName, () => new DiscordRpcClient(dir.FullName, Connect)
    {
        ExchangeToken = (code, cancel) =>
        {
            if (code != "synthetic" || cancel.IsCancellationRequested) throw new Exception("unexpected exchange");
            return Task.FromResult<string?>(++exchanges == 1 ? null : "new-test-token");
        }
    });
    List<bool> moves = [];
    service.MemberMoved += (_, joined) => moves.Add(joined);
    service.Start(true);
    server.WaitForConnectionAsync(ct).GetAwaiter().GetResult();
    Check(Receive().GetProperty("v").GetInt32() == 1, "IPC handshake");
    Dispatch("READY", new { });
    Reply(Request("AUTHENTICATE"), new { user = new { id = "11", username = "Test" } });
    Reply(Request("GET_VOICE_SETTINGS"), new { mute = false });
    Reply(Request("GET_SELECTED_VOICE_CHANNEL"), new { id = "a", guild_id = "g", voice_states = Array.Empty<object>() });
    Reply(Request("GET_GUILD"), new { name = "Test guild", afk_channel_id = "a" });
    Until(() => service.Voice.Channel?.IsAfk == true);
    Check(service.Voice.Channel?.GuildName == "Test guild", "late guild metadata reaches UI");
    var user = new { user = new { id = "123", username = "Alice" } };
    Dispatch("VOICE_STATE_CREATE", user);
    Dispatch("VOICE_STATE_UPDATE", user);
    Dispatch("SPEAKING_START", new { user_id = "123" });
    Dispatch("VOICE_SETTINGS_UPDATE", new { mute = true });
    Until(() => service.Voice.SelfMute);
    Check(moves.SequenceEqual([true]), "one join for create + update");
    Check(service.IsSpeaking("123"), "mute refresh preserves active speaker");
    Dispatch("SPEAKING_STOP", new { user_id = "123" });
    Dispatch("VOICE_STATE_DELETE", new { user_id = "123" });
    Until(() => service.Voice.Members.Count == 0);
    Check(moves.SequenceEqual([true, false]), "one leave");
    Dispatch("VOICE_STATE_CREATE", user);
    Dispatch("SPEAKING_START", new { user_id = "123" });
    Dispatch("VOICE_CHANNEL_SELECT", new { channel_id = "old" });
    string stale = Request("GET_SELECTED_VOICE_CHANNEL");
    Until(() => service.Voice.Channel?.Id == "old");
    Check(service.Voice.Members.Count == 0, "selection immediately removes prior roster");
    Dispatch("VOICE_CHANNEL_SELECT", new { channel_id = "b" });
    Reply(Request("GET_SELECTED_VOICE_CHANNEL"), new { id = "b", voice_states = new[] { user } });
    Reply(stale, new { id = "old" });
    Dispatch("VOICE_STATE_DELETE", new { channel_id = "a", user_id = "123" });
    Dispatch("VOICE_SETTINGS_UPDATE", new { mute = false });
    Until(() => !service.Voice.SelfMute);
    Check(service.Voice.Channel?.Id == "b" && service.Voice.Channel.GuildId == null && !service.IsSpeaking("123"),
        "DM clears previous guild and speaking, late snapshot ignored");
    Check(service.Voice.Members.Count == 1, "late delete from old channel ignored");

    Check(moves.SequenceEqual([true, false, true]), "no join notification for initial roster");
    var configPath = Path.Combine(dir.FullName, "bridge.json");
    var config = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(configPath));
    using var socket = new ClientWebSocket();
    socket.Options.SetRequestHeader("Origin", "https://discord.com");
    socket.ConnectAsync(new Uri($"ws://127.0.0.1:{config.GetProperty("port")}/"), ct).GetAwaiter().GetResult();
    void Plugin(object frame) => socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(frame)),
        WebSocketMessageType.Text, true, ct).GetAwaiter().GetResult();
    JsonElement ReadPlugin()
    {
        byte[] buffer = new byte[4096];
        var read = socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
        Until(() => read.IsCompleted);
        return JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, read.GetAwaiter().GetResult().Count));
    }
    Plugin(new { t = "hello", token = config.GetProperty("token"), plugin = "probe",
        caps = new { scopedControls = true, media = true, mediaActions = true, channelActions = false } });
    Check(ReadPlugin().GetProperty("t").GetString() == "welcome", "plugin authenticated");
    Plugin(new { t = "self", user = new { id = "22", name = "Bridge" } });
    Plugin(new { t = "voice", channel = new { id = "b", name = "Backup", isAfk = true },
        members = new[] { new { id = "123", name = "Alice" } } });
    Until(() => service.Voice.Channel?.IsAfk == true);
    Check(service.Me?.Id == "11" && service.Voice.Channel?.Name != "Backup", "RPC wins, bridge supplies AFK");
    // The bridge is on a different account. A snapshot marks the end of the command batch.
    service.ToggleMute();
    service.ToggleDeafen();
    service.SetUserVolume("123", 125);
    service.Leave();
    service.Refresh();
    foreach (string cmd in new[] { "SET_VOICE_SETTINGS", "SET_VOICE_SETTINGS", "SET_USER_VOICE_SETTINGS", "SELECT_VOICE_CHANNEL" })
        Reply(Request(cmd), new { });
    Reply(Request("GET_VOICE_SETTINGS"), new { mute = true, deaf = true });
    Reply(Request("GET_SELECTED_VOICE_CHANNEL"), new { id = "b", voice_states = new[] { user } });
    Check(ReadPlugin().GetProperty("c").GetString() == "snapshot", "no duplicate to a different account");
    Until(() => service.Voice.SelfMute);
    var oldCall = service.Voice.Target;
    Plugin(new { t = "self", user = new { id = "11", name = "Bridge" } });
    Dispatch("VOICE_CHANNEL_SELECT", new { channel_id = "beta" });
    Send(new { nonce = Request("GET_SELECTED_VOICE_CHANNEL"), data = (object?)null });
    Plugin(new { t = "voice", channel = new { id = "beta", name = "Reserve" },
        members = new[] { new { id = "123", name = "Alice" } } });
    Until(() => service.Voice.Channel?.Name == "Reserve");
    Check(service.Voice.Members.Count == 1, "same account bridge supplies missing roster");
    Reply(Request("GET_SELECTED_VOICE_CHANNEL"), new { id = "beta", name = "Recovered", voice_states = new[] { user } });
    Until(() => service.Voice.Channel?.Name == "Recovered");
    int failures = 0;
    service.ControlFailed += _ => failures++;
    service.Leave(oldCall);
    Check(failures == 1, "stale button press cannot leave the new channel");
    Reply(Request("GET_VOICE_SETTINGS"), new { mute = false });
    Reply(Request("GET_SELECTED_VOICE_CHANNEL"), new { id = "beta", name = "Recovered", voice_states = new[] { user } });
    Check(ReadPlugin().GetProperty("c").GetString() == "snapshot", "stale click refreshes instead of controlling");
    Until(() => !service.Voice.SelfMute);
    service.ToggleMute();
    Send(new { nonce = Request("SET_VOICE_SETTINGS"), evt = "ERROR", data = new { message = "Denied" } });
    var fallback = ReadPlugin();
    Check(fallback.GetProperty("c").GetString() == "setMute" && fallback.GetProperty("value").GetBoolean()
        && fallback.GetProperty("accountId").GetString() == "11" && fallback.GetProperty("channelId").GetString() == "beta",
        "explicit rejection selects only the same call with an absolute desired state");
    Plugin(new { t = "ack", id = fallback.GetProperty("id"), ok = false });
    Until(() => failures == 2);
    Plugin(new { t = "self", user = new { id = "22", name = "Bridge" } });
    Plugin(new { t = "voice", channel = new { id = "b", name = "Backup" },
        members = new[] { new { id = "123", name = "Alice" } } });
    Plugin(new { t = "filters", available = false });
    Until(() => !service.FiltersAvailable);
    Check(failures == 2, "bridge rejection reaches UI without a repeated toggle");
    Dispatch("VOICE_CHANNEL_SELECT", new { channel_id = (string?)null });
    Until(() => service.Voice.Channel?.Name == "Backup");
    Plugin(new { t = "speaking", userId = "123", speaking = true });
    Until(() => service.IsSpeaking("123"));
    Check(service.IsRpcConnected, "bridge speaker active while RPC idle");
    server.Disconnect();
    Until(() => service.Me?.Id == "22");
    Check(service.InCall && service.IsSpeaking("123"), "RPC loss preserves bridge identity and speaker");
    int messages = 0;
    service.MessageReceived += _ => messages++;
    Plugin(new { t = "voice", members = new object?[] { null } });
    Plugin(new { t = "message", text = "incomplete" });
    Plugin(new { t = "speaking", userId = "123", speaking = false });
    Until(() => !service.IsSpeaking("123"));
    Check(messages == 0 && service.Voice.Members.Count == 1, "invalid plugin frames leave state intact");
    service.SetBridgeEnabled(false);
    Check(!service.InCall && service.Voice.Members.Count == 0 && !File.Exists(configPath), "leave clears call and bridge file");
    Check(service.ResetAuthorization() && !File.Exists(tokenFile) && service.Authorization == RpcAuthorization.Reset,
        "authorization reset clears disk and pauses RPC");
    service.RetryAuthorization();
    server.WaitForConnectionAsync(ct).GetAwaiter().GetResult();
    Receive();
    Dispatch("READY", new { });
    Send(new { nonce = Request("AUTHORIZE"), evt = "ERROR", data = new { message = "Denied" } });
    Until(() => service.Authorization == RpcAuthorization.Denied);
    Check(exchanges == 0, "denial waits for manual retry without exchange");
    server.Disconnect();
    service.RetryAuthorization();
    server.WaitForConnectionAsync(ct).GetAwaiter().GetResult();
    Receive();
    Dispatch("READY", new { });
    string consent = Request("AUTHORIZE");
    if (args.Contains("--slow-consent")) Thread.Sleep(TimeSpan.FromSeconds(21));
    Reply(consent, new { code = "synthetic" });
    Reply(Request("AUTHENTICATE"), new { user = new { id = "11", username = "Test" } });
    Reply(Request("GET_VOICE_SETTINGS"), new { mute = false });
    Reply(Request("GET_SELECTED_VOICE_CHANNEL"), new { id = "alpha", voice_states = Array.Empty<object>() });
    Until(() => service.Voice.Channel?.Id == "alpha");
    Check(exchanges == 2 && service.IsRpcConnected && cache.Load(ct) == "new-test-token"
        && !File.ReadAllText(tokenFile).Contains("new-test-token"),
        "interactive consent, transient exchange failure, single RPC connection and encrypted token");
    Check(service.ResetAuthorization() && !service.IsRpcConnected && !File.Exists(tokenFile),
        "reset also stops an established session");
    service.Stop();
    Check(!service.Linked && !service.Started && service.JoinedAt == default, "stop resets state");
}
finally
{
    foreach (var file in dir.EnumerateFiles()) file.Delete();
    dir.Delete();
}
