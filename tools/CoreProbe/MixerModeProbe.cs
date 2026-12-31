using System.Collections;
using System.Windows;
using System.Windows.Controls;
using DynamicIsland;

static class MixerModeProbe
{
    static void Check(bool success, string name)
    {
        if (!success) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    public static int Run()
    {
        var primary = new Native.Display((IntPtr)1, "primary", new Int32Rect(0, 0, 1920, 1080), true, 1);
        var secondary = new Native.Display((IntPtr)2, "secondary", new Int32Rect(-2560, -180, 2560, 1440), false, 1.5);
        Native.Display[] displays = [secondary, primary];
        Check(MainWindow.ChooseDisplay(displays, "", secondary.Handle, null) == primary, "display default is primary");
        Check(MainWindow.ChooseDisplay(displays, "secondary", primary.Handle, null) == secondary, "explicit display wins over active window");
        Check(MainWindow.ChooseDisplay(displays, ModesView.Follow, secondary.Handle, primary.Handle) == secondary, "active display wins when following");
        Check(MainWindow.ChooseDisplay(displays, ModesView.Follow, IntPtr.Zero, secondary.Handle) == secondary, "follow mode retains display when no active monitor");
        Check(MainWindow.ChooseDisplay([primary], "secondary", IntPtr.Zero, secondary.Handle) == primary, "removed display falls back to primary");
        Check(MainWindow.ChooseDisplay([], "", IntPtr.Zero, null) == null, "missing monitors leave positioning unchanged");
        Check(Native.DisplayPosition(secondary, 680, 20) == new Point(-1760, -180), "physical display placement honors negative coordinates and monitor DPI");
        foreach (var island in displays)
        {
            foreach (var foreground in displays)
                Check(MainWindow.ShouldHideForFullscreen(island, foreground.Handle, keepCall: false) == (island == foreground),
                    $"fullscreen on {foreground.Id} with island on {island.Id}");
            Check(!MainWindow.ShouldHideForFullscreen(island, island.Handle, keepCall: true), "call stays over fullscreen on " + island.Id);
            Check(!MainWindow.ShouldHideForFullscreen(island, IntPtr.Zero, keepCall: false), "windowed applications keep the island visible");
        }
        Check(Settings.ResolveMode(-1) == IslandMode.Normal && Settings.ResolveMode((int)IslandMode.Game) == IslandMode.Game &&
              Settings.ResolveMode((int)IslandMode.Economy) == IslandMode.Economy && FrameLoop.LimitForMode(IslandMode.Normal) == 0 &&
              FrameLoop.LimitForMode(IslandMode.Economy) > 0.03, "mode is exclusive and performance caps are opt-in");

        var mixer = new MixerView();
        var master = (ContentControl)mixer.FindName("Master");
        var apps = (ItemsControl)mixer.FindName("Apps");
        mixer.ShowChannels([new(null, "Master", 35, false), new(0, "System", 67, false)]);
        var rows = apps.ItemsSource.Cast<object>().ToArray();
        Check(master.Content != null && rows.Length == 1 && mixer.Height == 140, "master and app channels are separated");
        mixer.ShowChannels([new(null, "Master", 27, false), new(0, "System", 20, true)]);
        var updated = apps.ItemsSource.Cast<object>().Single();
        Check(ReferenceEquals(updated, rows[0]) && (string?)updated.GetType().GetProperty("Label")?.GetValue(updated) == "20%",
              "session row updates in place without rebuilding the list");
        mixer.ShowChannels([]);
        Check(master.Content == null && !apps.ItemsSource.Cast<object>().Any(), "closed sessions are removed");
        var slider = new Scrubber { Maximum = 100 };
        int changes = 0;
        slider.Changed += (_, _) => changes++;
        slider.Level = 42;
        Check(slider.Value == 42 && changes == 0, "refreshing the mixer does not write volume");
        return 0;
    }
}
