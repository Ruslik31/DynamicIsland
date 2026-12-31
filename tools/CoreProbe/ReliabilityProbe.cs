using System.Reflection;
using System.IO;
using System.Windows.Threading;
using DynamicIsland;

internal static class ReliabilityProbe
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static async Task Run(MainWindow window, Type view)
    {
        var type = window.GetType();
        FieldInfo Field(string name) => type.GetField(name, Hidden)!;
        object? Call(string name, params object?[] args) => type.GetMethod(name, Hidden)!.Invoke(window, args);
        object View(string name) => Enum.Parse(view, name);
        Field("_forcedView").SetValue(window, null);
        Field("_ringing").SetValue(window, true);
        Call("ShowTransient", View("Notice"), 1.8, true);
        foreach (string transient in new[] { "Volume", "Charge", "Message", "Focus" })
        {
            Call("ShowTransient", View(transient), .05, false);
            await Task.Delay(100);
            if (Field("_ringing").GetValue(window) is not true || Field("_view").GetValue(window)?.ToString() != "Notice")
                throw new Exception(transient + " interrupted the timer");
        }
        await Task.Delay(1650);
        if (Field("_ringing").GetValue(window) is true) throw new Exception("Alarm did not stop at its own deadline");
        Field("_ringing").SetValue(window, true);
        Call("ShowTransient", View("Notice"), 12d, true);
        Call("ToggleOpen");
        if (Field("_ringing").GetValue(window) is true) throw new Exception("Intentional click did not stop the alarm");
        Console.WriteLine("PASS silent alarm keeps its own deadline through four notifications and dismisses on click");

        var timer = (DispatcherTimer)Field("_updateCheckTimer").GetValue(window)!;
        var minutes = typeof(Settings).GetField("_updateMinutes", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new Exception("No configurable auto-check interval");
        minutes.SetValue(null, 120);
        Call("StartUpdateChecks");
        if (!timer.IsEnabled || timer.Interval != TimeSpan.FromSeconds(5)) throw new Exception("First update check delayed");
        foreach (int value in new[] { 120, 30, 60, 360, 1440, 0 })
        {
            minutes.SetValue(null, value);
            Call("ScheduleUpdateChecks", false);
            if (timer.IsEnabled != (value > 0) || (value > 0 && timer.Interval != TimeSpan.FromMinutes(value)))
                throw new Exception($"Invalid timer for {value} minutes");
        }
        if (((Updater)Field("_updater").GetValue(window)!).State != Updater.Stage.Idle)
            throw new Exception("Changing the period forced a request");
        Console.WriteLine("PASS automatic checks start after 5s, follow the selected interval and stop in manual mode");
        if (Settings.ValidUpdateMinutes(-5) != 120 || Settings.ValidUpdateMinutes(999) != 120 ||
            Settings.ValidUpdateMinutes(0) != 0) throw new Exception("Corrupt setting disabled automatic checks");
        string missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        string[] saved = [];
        var shelf = new Shelf(window.Dispatcher, [missing], paths => saved = paths);
        var offline = shelf.Items.Single();
        var loaded = new TaskCompletionSource<bool>();
        shelf.PictureLoaded += item => { if (item == offline) loaded.TrySetResult(item.Unavailable); };
        shelf.Add([AppContext.BaseDirectory]);
        if (saved.Length != 2 || saved[0] != missing) throw new Exception("Saving the shelf dropped a disconnected drive");
        if (!await loaded.Task.WaitAsync(TimeSpan.FromSeconds(4))) throw new Exception("Offline tile not marked");
        shelf.Remove(shelf.Items[0]);
        if (saved.Length != 1 || saved[0] != AppContext.BaseDirectory) throw new Exception("Explicit removal did not persist");
        Console.WriteLine("PASS shelf keeps offline paths until explicit removal");
    }
}
