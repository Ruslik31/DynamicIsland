using System.Diagnostics;
using DynamicIsland;

var folder = Path.Combine(Path.GetTempPath(), "island-update-probe-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(folder);
var exe = Path.Combine(folder, "island.exe");
var backup = exe + ".old";
var incoming = exe + ".new";
try
{
    Updater.VerifyDownload(10, 10, "sha256:abc", "sha256:ABC");
    foreach (var (done, total, digest) in new[] { (0, 0, ""), (9, 10, ""), (10, 10, "sha256:bad") })
    {
        try
        {
            Updater.VerifyDownload(done, total, digest, "sha256:abc");
            throw new Exception("Invalid update accepted");
        }
        catch (InvalidDataException) { }
        catch (IOException) { }
    }
    Console.WriteLine("PASS: empty, incomplete and mismatched downloads rejected");
    File.WriteAllText(exe, "previous");
    File.WriteAllText(incoming, "candidate");
    File.WriteAllText(backup, "historic");
    try
    {
        Updater.ReplaceAndLaunch(exe, backup, incoming, () =>
        {
            Require(File.ReadAllText(exe) == "candidate", "candidate staged before launch");
            throw new InvalidOperationException("simulated launch failure");
        });
        throw new Exception("launch error was swallowed");
    }
    catch (InvalidOperationException e) when (e.Message == "simulated launch failure") {}
    Require(File.ReadAllText(exe) == "previous", "launch failure restores previous exe");
    Require(File.ReadAllText(Directory.GetFiles(folder, "*.old.backup-*").Single()) == "historic", "old historic backup preserved");

    File.WriteAllText(incoming, "next candidate");
    File.WriteAllText(backup, "more history");
    Updater.ReplaceAndLaunch(exe, backup, incoming, Process.GetCurrentProcess);
    Require(File.ReadAllText(exe) == "next candidate", "stale backup does not block install");
    Require(File.ReadAllText(backup) == "previous", "current previous version remains available for rollback");
    Require(Directory.GetFiles(folder, "*.old.backup-*").Length == 2, "both historic backups are retained");
    Console.WriteLine("PASS: stale backup, successful replacement, and failed-launch rollback");
}
finally
{
    foreach (var p in Directory.EnumerateFiles(folder)) File.Delete(p);
    Directory.Delete(folder);
}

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
