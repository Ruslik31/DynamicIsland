using System.Diagnostics;
using System.Security.Cryptography;
using DynamicIsland;

if (args.Contains(Updater.RestartedFlag))
{
    if (args.Contains("--rollback")) return 5;
    await Updater.SignalReadyAsync();
    return 0;
}
if (args.Contains("--test-restart"))
{
    var file = Environment.ProcessPath!;
    if (!Path.GetFileName(Path.GetDirectoryName(file))!.StartsWith("island-update-probe-")) return 4;
    File.Copy(file, file + ".new");
    var updater = new Updater();
    var digest = "sha256:" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
    typeof(Updater).GetField("_digest", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(updater, digest);
    typeof(Updater).GetProperty(nameof(Updater.State))!.SetValue(updater, Updater.Stage.Installing);
    updater.CompleteInstall();
    return File.Exists(file + ".old") && File.Exists(file) ? 0 : 6;
}

if (args.Contains("--ready"))
{
    using var signal = EventWaitHandle.OpenExisting(args[1]);
    signal.Set();
    Thread.Sleep(1500);
    return 0;
}
if (args.Contains("--early-exit")) return 17;
if (args.Contains("--hang")) { Thread.Sleep(15000); return 1; }

var folder = Path.Combine(Path.GetTempPath(), "island-update-probe-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(folder);
var exe = Path.Combine(folder, "island.exe");
var backup = exe + ".old";
var incoming = exe + ".new";
try
{
    string hash = "sha256:" + new string('a', 64);
    Updater.VerifyDownload(10, 10, hash, hash.ToUpperInvariant());
    foreach (var (done, total, digest) in new[] { (0, 0, hash), (9, 10, hash), (10, 10, ""), (10, 10, "sha256:bad"), (10, 10, "sha256:" + new string('b',64)) })
    {
        try
        {
            Updater.VerifyDownload(done, total, digest, hash);
            throw new Exception("Invalid update accepted");
        }
        catch (InvalidDataException) { }
        catch (IOException) { }
    }
    try { Updater.VerifyDownload(10, 10, "sha256:abc", "sha256:abc"); throw new Exception("short digest accepted"); }
    catch (InvalidDataException) {}
    Console.WriteLine("PASS: empty, incomplete, unverified and mismatched downloads rejected");
    File.WriteAllText(exe, "previous");
    File.WriteAllText(incoming, "candidate");
    File.WriteAllText(backup, "historic");
    try
    {
        Updater.ReplaceAndLaunch(exe, backup, incoming, _ =>
        {
            Require(File.ReadAllText(exe) == "candidate", "candidate staged before launch");
            throw new InvalidOperationException("simulated launch failure");
        });
        throw new Exception("launch error was swallowed");
    }
    catch (InvalidOperationException e) when (e.Message == "simulated launch failure") {}
    Require(File.ReadAllText(exe) == "previous", "launch failure restores previous exe");
    Require(File.ReadAllText(Directory.GetFiles(folder, "*.old.backup-*").Single()) == "historic", "old historic backup preserved");

    File.WriteAllText(incoming, "doomed");
    try
    {
        Updater.ReplaceAndLaunch(exe, backup, incoming, _ =>
        {
            var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--early-exit") { UseShellExecute = false, CreateNoWindow = true })!;
            Require(p.WaitForExit(3000) && p.ExitCode == 17, "fixture did not exit as expected");
            return p;
        });
        throw new Exception("early crash reported success");
    }
    catch (InvalidOperationException) {}
    Require(File.ReadAllText(exe) == "previous", "crash must restore previous version");
    File.WriteAllText(incoming, "stalled");
    int pid = -1;
    try
    {
        Updater.ReplaceAndLaunch(exe, backup, incoming, _ =>
        {
            var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--hang") { UseShellExecute = false, CreateNoWindow = true })!;
            pid = p.Id;
            return p;
        }, TimeSpan.FromMilliseconds(400));
        throw new Exception("hung install reported success");
    }
    catch (TimeoutException) {}
    Require(File.ReadAllText(exe) == "previous", "hung update must be rolled back");
    try { using var child = Process.GetProcessById(pid); Require(child.HasExited, "child still running"); }
    catch (ArgumentException) {}
    Console.WriteLine("PASS: early exit and unresponsive new child roll back");
    File.WriteAllText(incoming, "next candidate");
    File.WriteAllText(backup, "more history");
    Updater.ReplaceAndLaunch(exe, backup, incoming, signal =>
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--ready {signal}") { UseShellExecute = false, CreateNoWindow = true }));
    Require(File.ReadAllText(exe) == "next candidate", "stale backup does not block install");
    Require(File.ReadAllText(backup) == "previous", "current previous version remains available for rollback");
    Require(Directory.GetFiles(folder, "*.old.backup-*").Length == 2, "both historic backups are retained");
    Console.WriteLine("PASS: stale backup, successful replacement, and failed-launch rollback");
    // Replace a running apphost in a private folder, exercising both named events and cleanup.
    foreach (string file in Directory.GetFiles(AppContext.BaseDirectory, "UpdaterProbe.*"))
        File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
    var host = Path.Combine(folder, "UpdaterProbe.exe");
    using var watchdog = Process.Start(new ProcessStartInfo(host, "--test-restart")
        { UseShellExecute = false, CreateNoWindow = true })!;
    Require(watchdog.WaitForExit(35000) && watchdog.ExitCode == 0, "running apphost handoff failed");
    Require(SpinWait.SpinUntil(() => !File.Exists(host + ".old"), 7000), "confirmed update did not remove the old exe");
    Require(File.Exists(host) && !File.Exists(host + ".new"), "unexpected apphost paths after restart");
    Console.WriteLine("PASS: running Windows executable restarted, signaled ready and removed its confirmed backup");
}
finally
{
    foreach (var p in Directory.EnumerateFiles(folder))
    {
        for (int attempt = 0; ; attempt++)
        {
            try { File.Delete(p); break; }
            catch (Exception ex) when (attempt < 20 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }
    Directory.Delete(folder);
}

return 0;

static void Require(bool good, string description)
{
    if (!good) throw new Exception(description);
}

namespace DynamicIsland
{
    static class App
    {
        public static void Log(Exception ex) => Console.Error.WriteLine(ex.Message);
    }
}
