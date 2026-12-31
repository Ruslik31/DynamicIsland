using System.Collections;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using DynamicIsland;

static class UpstreamProbe
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    internal static async Task Run(MainWindow window, IDictionary views, Type viewType)
    {
        var failures = new List<string>();
        void Check(bool success, string feature)
        {
            Console.WriteLine((success ? "PASS " : "FAIL ") + feature);
            if (!success) failures.Add(feature);
        }
        object Key(string name) => Enum.Parse(viewType, name);
        FieldInfo Field(string name) => typeof(MainWindow).GetField(name, Hidden)!;
        object? Call(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, Hidden)!.Invoke(window, args);
        async Task<FrameworkElement> Open(string name)
        {
            Call("MorphTo", Key(name));
            for (int i = 0; i < 110; i++) Call("AdvanceShape", .025d);
            window.UpdateLayout();
            await Task.Delay(100);
            return (FrameworkElement)views[Key(name)]!;
        }

        string[] deferred = ["Menu", "TimerSet", "RecordSet", "Place", "Qr"];
        var weather = (WeatherService)Field("_weather").GetValue(window)!;
        var report = typeof(WeatherService).GetProperty(nameof(WeatherService.Now))!;
        report.SetValue(weather, null);
        Call("SyncRecord");
        Call("SyncWeather");
        Call("SyncShelf");
        Call("SyncDiscordTexts");
        Call("UpdateSwitches", false);
        Check(!deferred.Any(n => views.Contains(Key(n))), "service callbacks leave five secondary pages unallocated");
        var slider = new Scrubber { Level = 42, Maximum = 100 };
        var share = (Spring)typeof(Scrubber).GetField("_share", Hidden)!.GetValue(slider)!;
        Check(share.Value == .42, "mixer thumb position independent of binding order");
        typeof(Scrubber).GetField("_dragging", Hidden)!.SetValue(slider, true);
        slider.Level = 10;
        Check(slider.Value == 42, "background volume updates do not fight a drag on the containing row");

        var hwnd = new WindowInteropHelper(window).Handle;
        double HeightDip() => Native.WindowBounds(hwnd).Height / VisualTreeHelper.GetDpi(window).DpiScaleY;
        await Open("Idle");
        Check(HeightDip() is >= 75 and <= 100, $"compact HWND settled at {HeightDip():F1} DIP");
        Call("StartTimer", TimeSpan.FromMinutes(5));
        var menu = await Open("Menu");
        Check(HeightDip() > 600 && menu.IsVisible, "menu expands the native surface before opening");
        var weatherIcon = (Icon)menu.FindName("MenuWeatherIcon");
        Check(weatherIcon.Kind == Glyph.CloudSun, "menu retains the neutral icon before a weather report");
        report.SetValue(weather, new WeatherService.Report(-9, -15, 3, Sky.Snow, false, []));
        Call("SyncWeather");
        Check(weatherIcon.Kind == Glyph.Snow, "menu receives the weather report after opening");
        Check(menu.FindName("MenuTimer") is Digits { Text.Length: > 0 } &&
            menu.FindName("MenuDiscord") is TextBlock { Text.Length: > 0 }, "late menu reflects timer and Discord state");
        Call("StopTimer");
        Check(((Digits)menu.FindName("MenuTimer")).Text == "", "timer stop clears the instantiated menu");
        foreach (var name in deferred)
        {
            var first = await Open(name);
            await Open("Voice");
            Check(ReferenceEquals(first, await Open(name)) && first.IsVisible, name + " reuses its first page");
        }
        await Open("MediaBig");
        var media = (MediaService)Field("_media").GetValue(window)!;
        var lyrics = (LyricsService)Field("_lyrics").GetValue(window)!;
        var candidate = typeof(LyricsService).GetNestedType("Candidate", BindingFlags.NonPublic)!;
        var source = Array.CreateInstance(candidate, 1);
        var lines = Enumerable.Range(0, 12).Select(i => new LyricsService.Line(TimeSpan.FromSeconds(i * 5), "Offline line " + i)).ToArray();
        source.SetValue(Activator.CreateInstance(candidate, 60d, 55d, lines), 0);
        var found = Array.CreateInstance(candidate.MakeArrayType(), 1);
        found.SetValue(source, 0);
        typeof(LyricsService).GetField("_found", Hidden)!.SetValue(lyrics, found);
        typeof(MediaService).GetField("_duration", Hidden)!.SetValue(media, TimeSpan.FromSeconds(60));
        void Jump(int seconds)
        {
            typeof(MediaService).GetField("_position", Hidden)!.SetValue(media, TimeSpan.FromSeconds(seconds));
            Call("UpdatePlayerLyrics", true);
        }
        Jump(0);
        var row = (Lyric)window.PlayerLyricLines.Children[0];
        var letters = typeof(Lyric).GetField("_parting", Hidden)!;
        row.Part(new Point(18, 8), .03);
        Check(letters.GetValue(row) != null, "hover prepares an individual lyric line");
        Jump(45);
        Check(letters.GetValue(row) == null, "scrolling far away releases the previous letters");
        Jump(0);
        row.Part(new Point(18, 8), .03);
        Check(letters.GetValue(row) != null, "scrolling back can prepare letters again");
        for (int i = 0; i < 150; i++) Call("AdvanceSeek", .025d);
        await Task.Delay(400);
        var hiddenBar = window.SeekLines.Opacity == 0 ? window.SeekLines : window.SeekPlain;
        var time = typeof(LineBar).GetField("_time", Hidden)!;
        double before = (double)time.GetValue(hiddenBar)!;
        Call("AdvanceSeek", .025d);
        Check(hiddenBar.Opacity == 0 && before == (double)time.GetValue(hiddenBar)!, "fully transparent progress bar skips frame work");
        bool Step(Point? pointer) => (bool)Call("AdvancePlayerSeek", .025d, pointer)!;
        var spot = new Point(122, 8);
        for (int i = 0; i < 180; ++i) Step(spot);
        Check(!Step(spot), "stationary pointer does not keep paused playback rendering");
        Check(Step(null), "leaving the bar starts the reverse animation");
        for (int i = 0; i < 180; ++i) Step(null);
        Check(!Step(null), "pointer exit animation settles");
        Call("MorphTo", Key("Menu"));
        Call("MorphTo", Key("Idle"));
        await Open("VoiceBig");
        Check(HeightDip() > 600 && window.VoiceBigView.IsVisible, "rapid reversal retains the open Discord surface");
        await Open("Voice");
        Check(HeightDip() <= 100, "compact Discord releases excess window height");
        foreach (var name in new[] { "Mixer", "Modes" })
        {
            // Measure a detached instance of the production template. No physical display settings change.
            var template = (DataTemplate)window.Host.Resources["Lazy" + name];
            var page = (Grid)template.LoadContent();
            var root = new Grid { UseLayoutRounding = true };
            root.Resources.MergedDictionaries.Add(window.Resources);
            root.Children.Add(page);
            var control = (UserControl)page.FindName(name + "Panel");
            if (control is MixerView mixer)
            {
                var channels = new List<AudioService.Channel> { new(null, "Master", 35, false) };
                for (int i = 0; i < 8; ++i) channels.Add(new(0, "Test " + i, 50, false));
                mixer.ShowChannels(channels);
                page.Height = mixer.Height;
            }
            var rows = (RowList)control.FindName("Rows");
            foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2 })
            {
                VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
                Invalidate(root);
                var size = new Size(page.Width, page.Height);
                root.Measure(size);
                root.Arrange(new Rect(size));
                Check(VisualTreeHelper.GetDpi(rows).DpiScaleY == scale && rows.ActualHeight > 0 &&
                      VisualTreeHelper.GetClip(rows) == null, $"{name} highlights fit at {scale * 100}%");
            }
            root.Resources.MergedDictionaries.Clear();
        }
        if (failures.Count > 0) throw new Exception(string.Join(", ", failures));

        static void Invalidate(DependencyObject node)
        {
            if (node is UIElement element) element.InvalidateMeasure();
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Invalidate(VisualTreeHelper.GetChild(node, i));
        }
    }
}
