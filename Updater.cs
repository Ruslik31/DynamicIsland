using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace DynamicIsland;

sealed class Updater
{
    public enum Stage { Idle, Checking, Latest, Available, Loading, Installing, Failed }

    public const string RestartedFlag = "--updated";

    const string LatestReleaseUrl = "https://api.github.com/repos/Ruslik31/DynamicIsland/releases/latest";
    const string AssetName = "DiscordIsland.exe";
    const string HashPrefix = "sha256:";
    const int MaxNotes = 6;
    const int BufferSize = 1 << 16;
    const string ReadyPrefix = @"Local\DiscordIsland.Ready.";
    const string ReadyVariable = "DISCORDISLAND_UPDATE_READY";
    static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(30);
    static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(15);
    static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);
    static readonly HttpClient Http;

    static Updater()
    {
        CurrentVersion = Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0));
        Http = CreateClient(CurrentVersion);
    }

    string _downloadUrl = "", _digest = "";
    DateTime _checkedAt;

    public static Version CurrentVersion { get; }

    public event Action? Changed;

    public Stage State { get; private set; }
    public bool IsUpdating => State is Stage.Loading or Stage.Installing;

    public Version? LatestVersion { get; private set; }

    public string[] Notes { get; private set; } = [];

    public int Percent { get; private set; }

    public long DownloadedBytes { get; private set; }

    public long TotalBytes { get; private set; }

    static string ExePath => Environment.ProcessPath ?? "";
    static string OldPath => ExePath + ".old";
    static string DownloadPath => ExePath + ".new";

    public async Task CheckAsync(bool force = false)
    {
        if (State == Stage.Checking || IsUpdating) return;
        if (!force && State != Stage.Failed && DateTime.UtcNow - _checkedAt < CheckInterval) return;

        SetState(Stage.Checking);
        try
        {
            using var timeout = new CancellationTokenSource(CheckTimeout);
            using var document = JsonDocument.Parse(await Http.GetStringAsync(LatestReleaseUrl, timeout.Token));
            JsonElement release = document.RootElement;
            LatestVersion = Normalize(Version.Parse(release.GetProperty("tag_name").GetString()!.TrimStart('v')));
            Notes = release.TryGetProperty("body", out JsonElement body) ? ParseNotes(body.GetString() ?? "") : [];
            _downloadUrl = _digest = "";
            TotalBytes = 0;
            foreach (JsonElement asset in release.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != AssetName) continue;
                _downloadUrl = asset.GetProperty("browser_download_url").GetString() ?? "";
                if (asset.TryGetProperty("digest", out JsonElement digest)) _digest = digest.GetString() ?? "";
                if (asset.TryGetProperty("size", out JsonElement size)) TotalBytes = size.GetInt64();
            }
            _checkedAt = DateTime.UtcNow;
            SetState(LatestVersion > CurrentVersion && _downloadUrl.Length > 0 ? Stage.Available : Stage.Latest);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            SetState(Stage.Failed);
        }
    }

    public bool RequiresManualDownload => State == Stage.Available && !HasDigest(_digest);

    public async Task<bool> PrepareInstallAsync()
    {
        if (State != Stage.Available || RequiresManualDownload) return false;

        Percent = 0;
        DownloadedBytes = 0;
        SetState(Stage.Loading);
        try
        {
            await DownloadAsync();
            SetState(Stage.Installing);
            return true;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            try { File.Delete(DownloadPath); }
            catch { }
            SetState(Stage.Failed);
            return false;
        }
    }

    async Task DownloadAsync()
    {
        using var stalled = new CancellationTokenSource(StallTimeout);
        using HttpResponseMessage response = await Http.GetAsync(_downloadUrl, HttpCompletionOption.ResponseHeadersRead, stalled.Token);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? TotalBytes, done = 0;
        if (TotalBytes > 0 && total != TotalBytes) throw new InvalidDataException("Unexpected release asset size.");
        if (total > 0) TotalBytes = total;

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (Stream from = await response.Content.ReadAsStreamAsync(stalled.Token))
        await using (var to = new FileStream(DownloadPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, true))
        {
            var buffer = new byte[BufferSize];
            int read;
            while ((read = await from.ReadAsync(buffer, stalled.Token)) > 0)
            {
                stalled.CancelAfter(StallTimeout);
                await to.WriteAsync(buffer.AsMemory(0, read));
                sha.AppendData(buffer, 0, read);
                done += read;
                int percent = total > 0 ? (int)(done * 100 / total) : 0;
                DownloadedBytes = done;
                if (percent == Percent) continue;
                Percent = percent;
                Changed?.Invoke();
            }
        }

        VerifyDownload(done, total, _digest, HashPrefix + Convert.ToHexString(sha.GetHashAndReset()));
        TotalBytes = DownloadedBytes = done;
        Percent = 100;
    }

    static bool HasDigest(string digest) => digest.Length == HashPrefix.Length + 64
        && digest.StartsWith(HashPrefix, StringComparison.OrdinalIgnoreCase)
        && digest.AsSpan(HashPrefix.Length).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;

    internal static void VerifyDownload(long done, long total, string digest, string hash)
    {
        if (done == 0) throw new InvalidDataException("Empty update.");
        if (total > 0 && done != total) throw new IOException($"The update came short: {done} of {total} bytes.");
        if (!HasDigest(digest) || !hash.Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The update does not match the hash GitHub gives for it.");
    }

    // The old UI has stopped and released the mutex. Its process stays alive to supervise the new one.
    public void CompleteInstall()
    {
        if (State != Stage.Installing) return;
        try
        {
            ReplaceAndLaunch(ExePath, OldPath, DownloadPath, signal =>
            {
                using var file = new FileStream(ExePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                VerifyDownload(file.Length, TotalBytes, _digest, HashPrefix + Convert.ToHexString(SHA256.HashData(file)));
                var start = new ProcessStartInfo(ExePath, RestartedFlag) { UseShellExecute = false };
                start.Environment[ReadyVariable] = signal;
                return Process.Start(start);
            });
        }
        catch (Exception ex)
        {
            App.Log(ex);
            // A failed rollback may have left an unconfirmed file at ExePath.
            if (ex is AggregateException) return;
            try
            {
                using var previous = Process.Start(new ProcessStartInfo(ExePath, RestartedFlag + " --rollback")
                    { UseShellExecute = false });
            }
            catch (Exception restartError) { App.Log(restartError); }
        }
    }

    internal static void ReplaceAndLaunch(string exePath, string oldPath, string downloadPath,
        Func<string, Process?> launch, TimeSpan? timeout = null)
    {
        // A recovery copy left by a previous interrupted update must not block this one.
        if (!File.Exists(downloadPath)) throw new FileNotFoundException("The update file is missing.", downloadPath);
        string name = ReadyPrefix + Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        using var confirmed = new EventWaitHandle(false, EventResetMode.ManualReset, name + ".ok");
        if (File.Exists(oldPath)) File.Move(oldPath, $"{oldPath}.backup-{Guid.NewGuid():N}");
        File.Move(exePath, oldPath);
        try
        {
            File.Move(downloadPath, exePath);
            using Process restarted = launch(name)
                ?? throw new InvalidOperationException("Could not start the updated executable.");
            var clock = Stopwatch.StartNew();
            while (!ready.WaitOne(100))
            {
                if (restarted.HasExited) throw new InvalidOperationException($"Update exited with {restarted.ExitCode} before startup.");
                if (clock.Elapsed < (timeout ?? TimeSpan.FromSeconds(30))) continue;
                try { restarted.Kill(); }
                catch (InvalidOperationException) when (restarted.HasExited) {}
                if (!restarted.WaitForExit(3000)) throw new TimeoutException("The unresponsive update could not be stopped.");
                throw new TimeoutException("The update did not finish starting.");
            }
            if (restarted.WaitForExit(750))
                throw new InvalidOperationException($"Update exited with {restarted.ExitCode} during startup.");
            confirmed.Set();
        }
        catch (Exception installError)
        {
            try { File.Move(oldPath, exePath, overwrite: true); }
            catch (Exception rollbackError)
            {
                throw new AggregateException("Update failed and the previous executable could not be restored. The backup was kept.", installError, rollbackError);
            }
            throw;
        }
    }

    public static async Task SignalReadyAsync()
    {
        string? name = Environment.GetEnvironmentVariable(ReadyVariable);
        Environment.SetEnvironmentVariable(ReadyVariable, null);
        if (name == null || !name.StartsWith(ReadyPrefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(name[ReadyPrefix.Length..], "N", out _)) return;
        try
        {
            using var signal = EventWaitHandle.OpenExisting(name);
            using var confirmed = EventWaitHandle.OpenExisting(name + ".ok");
            signal.Set();
            if (!await Task.Run(() => confirmed.WaitOne(TimeSpan.FromSeconds(5)))) return;
        }
        catch (Exception ex) { App.Log(ex); return; }
        for (int attempt = 0; attempt < 10 && File.Exists(OldPath); attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(1));
            try { File.Delete(OldPath); return; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    void SetState(Stage stage)
    {
        State = stage;
        Changed?.Invoke();
    }

    static string[] ParseNotes(string notes) => notes.Split('\n')
        .Select(line => line.Trim())
        .Where(line => line.Length > 2 && line[0] is '-' or '*' or '•' && line[1] == ' ')
        .Select(line => line[2..].Replace("**", "").Replace("`", "").Trim())
        .Where(line => line.Length > 0 && !line.Contains("http", StringComparison.OrdinalIgnoreCase))
        .Take(MaxNotes)
        .ToArray();

    static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));

    static HttpClient CreateClient(Version current)
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DiscordIsland/" + current);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }
}
