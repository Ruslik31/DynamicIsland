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
    const int CleanUpAttempts = 10;
    static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(30);
    static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(15);
    static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);
    static readonly TimeSpan CleanUpRetry = TimeSpan.FromSeconds(1);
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

    public async Task<bool> InstallAsync()
    {
        if (State != Stage.Available) return false;

        Percent = 0;
        DownloadedBytes = 0;
        SetState(Stage.Loading);
        try
        {
            await DownloadAsync();
            SetState(Stage.Installing);
            await Task.Run(() => ReplaceAndLaunch(ExePath, OldPath, DownloadPath,
                () => Process.Start(new ProcessStartInfo(ExePath, RestartedFlag) { UseShellExecute = false })));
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

    internal static void VerifyDownload(long done, long total, string digest, string hash)
    {
        if (done == 0) throw new InvalidDataException("Empty update.");
        if (total > 0 && done != total) throw new IOException($"The update came short: {done} of {total} bytes.");
        if (digest.Length > 0 && !hash.Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The update does not match the hash GitHub gives for it.");
    }

    internal static void ReplaceAndLaunch(string exePath, string oldPath, string downloadPath, Func<Process?> launch)
    {
        // A recovery copy left by a previous interrupted update must not block this one.
        if (!File.Exists(downloadPath)) throw new FileNotFoundException("The update file is missing.", downloadPath);
        if (File.Exists(oldPath)) File.Move(oldPath, $"{oldPath}.backup-{Guid.NewGuid():N}");
        File.Move(exePath, oldPath);
        try
        {
            File.Move(downloadPath, exePath);
            using Process restarted = launch()
                ?? throw new InvalidOperationException("Could not start the updated executable.");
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

    public static void CleanUp() => Task.Run(async () =>
    {
        for (int attempt = 0; attempt < CleanUpAttempts && File.Exists(OldPath); attempt++)
        {
            try { File.Delete(OldPath); }
            catch { await Task.Delay(CleanUpRetry); }
        }
    });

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
