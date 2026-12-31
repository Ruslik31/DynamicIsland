using System.Collections;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Interop;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using DynamicIsland;

// Run the real WPF tree in preview mode. Keep test-only reflection outside the app.
static class ViewProbe
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    static Rect MascotInk(BassMascot mascot) => mascot.DrawingBounds();

    internal static void CheckEarRegion(MainWindow window, BassMascot mascot, BassMascot.Pose pose, double? center = null)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var overlay = mascot.ExternalEars
            ? (DiscordEarOverlay)typeof(MainWindow).GetField("_discordEarOverlay", Hidden)!.GetValue(window)!
            : null;
        _ = MascotInk(mascot);
        if (center is double x)
        {
            Point gap = mascot.PointToScreen(new(x, pose.Pill.Top - 3.5));
            Point body = mascot.PointToScreen(new(x, pose.Pill.Top + 8));
            if (!Native.OutsideShape(hwnd, (int)gap.X, (int)gap.Y) ||
                Native.OutsideShape(hwnd, (int)body.X, (int)body.Y))
                throw new Exception("The native island region captures input between the ears or lost its body");
        }
        foreach (string field in new[] { "_leftEar", "_rightEar" })
        {
            var matrix = (MatrixTransform)typeof(BassMascot).GetField(field, Hidden)!.GetValue(mascot)!;
            var ear = matrix.Transform(new Point(-3, -4));
            Point spot = mascot.PointToScreen(ear + new Vector(pose.Pill.Left + pose.Pill.Width / 2, pose.Pill.Top));
            if (overlay != null)
            {
                if (overlay.Handle == IntPtr.Zero || !Native.IsClickThrough(overlay.Handle) ||
                    !Native.WindowBounds(overlay.Handle).Contains(spot) || overlay.DrawingBounds.IsEmpty)
                    throw new Exception($"The click-through ear band lost {field} at {spot}");
            }
            else if (Native.OutsideShape(hwnd, (int)spot.X, (int)spot.Y))
                throw new Exception($"Native region clipped {field} at {spot} in {pose.Pill}");
        }
    }

    static bool DrawsMascot(BassMascot mascot)
    {
        int width = (int)Math.Ceiling(mascot.ActualWidth), height = (int)Math.Ceiling(mascot.ActualHeight);
        if (width <= 0 || height <= 0) return false;
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var tile = new DrawingVisual();
        using (var ctx = tile.RenderOpen())
            ctx.DrawRectangle(new VisualBrush(mascot) { Stretch = Stretch.Fill }, null, new Rect(0, 0, width, height));
        image.Render(tile);
        byte[] pixels = new byte[width * height * 4];
        image.CopyPixels(pixels, width * 4, 0);
        return pixels.Where((value, i) => i % 4 == 3 && value >= 18).Any();
    }

    enum RimTint { Warm, Green, Blue }

    static bool RendersTintedEarsAboveRim(MainWindow window, Rect silhouette, Rect pill, RimTint expected, BassMascot? cat = null)
    {
        var toWindow = window.Island.TransformToAncestor(window);
        Rect ears = toWindow.TransformBounds(new Rect(silhouette.Left, silhouette.Top, silhouette.Width, pill.Top - silhouette.Top));
        int width = (int)Math.Ceiling(window.ActualWidth), height = (int)Math.Ceiling(window.ActualHeight);
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var overlay = cat is { ExternalEars: true }
            ? (DiscordEarOverlay)typeof(MainWindow).GetField("_discordEarOverlay", Hidden)!.GetValue(window)!
            : null;
        image.Render(overlay?.Visual ?? window);
        int x = (int)Math.Floor(ears.Left), y = (int)Math.Floor(ears.Top);
        int w = (int)Math.Ceiling(ears.Right) - x, h = (int)Math.Floor(ears.Bottom) - y;
        var pixels = new byte[w * h * 4];
        image.CopyPixels(new Int32Rect(x, y, w, h), pixels, w * 4, 0);
        bool left = false, right = false;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int tint = expected switch
            {
                RimTint.Warm => pixels[i + 2] - pixels[i],
                RimTint.Green => pixels[i + 1] - pixels[i + 2],
                _ => pixels[i] - pixels[i + 2]
            };
            if (pixels[i + 3] < 30 || tint < 24) continue;
            if (i / 4 % w < w / 2) left = true;
            else right = true;
        }
        return left && right;
    }

    static System.Windows.Media.Imaging.BitmapSource AvatarBitmap(Color a, Color b)
    {
        const int size = 24;
        byte[] pixels = new byte[size * size * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            Color c = i / 4 % size < size / 2 ? a : b;
            pixels[i] = c.B;
            pixels[i + 1] = c.G;
            pixels[i + 2] = c.R;
            pixels[i + 3] = 255;
        }
        return System.Windows.Media.Imaging.BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
    }

    public static int Run()
    {
        App.PreviewAutoExit = false;
        var app = new App();
        app.InitializeComponent();
        bool finished = false;
        app.DispatcherUnhandledException += (_, e) => Console.Error.WriteLine(e.Exception);
        app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var window = app.Windows.OfType<MainWindow>().Single();
                var type = window.GetType();
                var views = (IDictionary)type.GetField("_views", Hidden)!.GetValue(window)!;
                var morph = type.GetMethod("MorphTo", Hidden)!;
                var voice = views.Keys.Cast<object>().Single(k => k.ToString() == "VoiceBig");
                await Task.Delay(350);
                if (Environment.GetCommandLineArgs().Contains("--upstream"))
                {
                    await UpstreamProbe.Run(window, views, voice.GetType());
                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--reliability"))
                {
                    await ReliabilityProbe.Run(window, voice.GetType());
                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--player-policies"))
                {
                    await PlayerPolicyProbe.Run(window, voice.GetType());
                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--display"))
                {
                    await DisplayProbe.Run(window, views, voice.GetType());
                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--outside"))
                {
                    await Task.Delay(750);
                    var panel = type.GetProperty("_panel", Hidden)!;
                    var dismiss = type.GetMethod("DismissOutside", Hidden)!.CreateDelegate<Action>(window);
                    var hwnd = new WindowInteropHelper(window).Handle;
                    using var listener = new OutsideClick(HwndSource.FromHwnd(hwnd), dismiss);
                    type.GetField("_outsideClick", Hidden)!.SetValue(window, listener);
                    var inside = window.Island.PointToScreen(new Point(310, 55));
                    var outside = window.PointToScreen(new Point(5, 5));
                    foreach (string name in new[] { "Menu", "Voice", "Player", "Place", "Settings" })
                    {
                        panel.SetValue(window, Enum.Parse(panel.PropertyType, name));
                        if (!(bool)typeof(OutsideClick).GetField("_registered", Hidden)!.GetValue(listener)!)
                            throw new Exception("Mouse input registration failed");
                        listener.Check((int)inside.X, (int)inside.Y);
                        if (panel.GetValue(window)!.ToString() != name) throw new Exception("Inside click closed " + name);
                        var picker = type.GetField("_pickingFiles", Hidden)!;
                        picker.SetValue(window, true);
                        listener.Check((int)outside.X, (int)outside.Y);
                        picker.SetValue(window, false);
                        if (panel.GetValue(window)!.ToString() != name) throw new Exception("Dialog guard failed");
                        type.GetField("_shrinkGraceUntil", Hidden)!.SetValue(window, 9999d);
                        listener.Check((int)outside.X, (int)outside.Y);
                        if (panel.GetValue(window)!.ToString() != "None") throw new Exception("Outside click did not close " + name);
                        Console.WriteLine($"PASS {name} panel state, inside/outside HWND hit test and file dialog guard");
                    }
                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--seek-idle"))
                {
                    var player = views.Keys.Cast<object>().Single(k => k.ToString() == "MediaBig");
                    var idle = views.Keys.Cast<object>().Single(k => k.ToString() == "Idle");
                    var loop = (FrameLoop)type.GetField("_seekLoop", Hidden)!.GetValue(window)!;
                    var wake = type.GetMethod("WakeSeek", Hidden)!.CreateDelegate<Action>(window);
                    var rows = window.PlayerLyricLines.Children;
                    morph.Invoke(window, [player]);
                    wake();
                    if (!loop.Running) throw new Exception("Player seek loop did not wake");
                    var seek = window.SeekArea;
                    var originalHitTest = seek.IsHitTestVisible;
                    seek.IsHitTestVisible = false;
                    await Task.Delay(3500);
                    if (loop.Running) throw new Exception("Paused seek loop did not settle");
                    Console.WriteLine("PASS paused seek loop releases its frame subscription");
                    var media = type.GetField("_media", Hidden)!.GetValue(window)!;
                    media.GetType().GetField("_duration", Hidden)!.SetValue(media, TimeSpan.FromSeconds(120));
                    media.GetType().GetField("_position", Hidden)!.SetValue(media, TimeSpan.FromSeconds(30));
                    type.GetMethod("RefreshSeek", Hidden)!.Invoke(window, null);
                    if (!loop.Running) throw new Exception("Paused position change did not wake the seek loop");
                    await Task.Delay(250);
                    if (window.PosText.Text != "0:30") throw new Exception("Paused position did not reach the seek label");
                    Console.WriteLine("PASS paused position changes wake rendering and refresh the seek label");
                    seek.IsHitTestVisible = originalHitTest;
                    var rebuild = type.GetMethod("BuildPlayerLyrics", Hidden)!;
                    rebuild.Invoke(window, [new LyricsService.Line[] { new(TimeSpan.Zero, "A") }]);
                    if (rows.Count != 1) throw new Exception("Lyrics probe did not create its row");
                    morph.Invoke(window, [idle]);
                    await Task.Delay(500);
                    if (rows.Count != 0 || loop.Running) throw new Exception("Hidden player kept lyrics rows or seek loop");
                    Console.WriteLine("PASS hidden player releases its lyrics rows and frame loop");

                    var headset = views.Keys.Cast<object>().Single(k => k.ToString() == "Headset");
                    var gadget = window.HeadsetGadget;
                    var frames = typeof(Gadget).GetField("_frames", Hidden)!;
                    for (int i = 0; i < 2; i++)
                    {
                        morph.Invoke(window, [headset]);
                        gadget.Play(Gadget.Model.Earbuds, false, TimeSpan.Zero, TimeSpan.FromSeconds(3));
                        await Task.Delay(300);
                        if (((Array)frames.GetValue(gadget)!).Length == 0) throw new Exception("Headset animation has no frames");
                        morph.Invoke(window, [idle]);
                        await Task.Delay(500);
                        if (((Array)frames.GetValue(gadget)!).Length != 0) throw new Exception("Hidden headset held its decoded frames");
                    }
                    Console.WriteLine("PASS headset animation releases and reloads frames on two openings");
                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--lazy-pages"))
                {
                    var viewType = voice.GetType();
                    object Key(string name) => Enum.Parse(viewType, name);
                    string[] pages = ["Settings", "Look", "Lyrics", "Update", "Shelf", "Weather"];
                    if (pages.Any(name => views.Contains(Key(name))))
                        throw new Exception("Settings pages were allocated at startup");
                    if (views.Contains(Key("Activities")) || type.GetField("_activityReader", Hidden)!.GetValue(window) != null)
                        throw new Exception("Activities scanned or allocated at startup");

                    type.GetMethod("UpdateSwitches", Hidden)!.Invoke(window, [false]);
                    type.GetMethod("RefreshLookPage", Hidden)!.Invoke(window, null);
                    var refreshUpdate = type.GetMethod("RefreshUpdatePage", Hidden)!;
                    var updater = type.GetField("_updater", Hidden)!.GetValue(window)!;
                    typeof(Updater).GetProperty(nameof(Updater.State))!.SetValue(updater, Updater.Stage.Loading);
                    typeof(Updater).GetProperty(nameof(Updater.Percent))!.SetValue(updater, 42);
                    typeof(Updater).GetProperty(nameof(Updater.LatestVersion))!.SetValue(updater, new Version(1, 7, 9));
                    refreshUpdate.Invoke(window, null);
                    if (window.LoadingText.Text != "42%") throw new Exception("Compact progress depends on the update page");
                    typeof(Updater).GetProperty(nameof(Updater.State))!.SetValue(updater, Updater.Stage.Available);
                    typeof(Updater).GetProperty(nameof(Updater.Notes))!.SetValue(updater, new[] { "Offline test note" });
                    refreshUpdate.Invoke(window, null);
                    type.GetMethod("SyncAccent", Hidden)!.Invoke(window, [false]);
                    type.GetMethod("SyncShelf", Hidden)!.Invoke(window, null);
                    type.GetMethod("SyncWeather", Hidden)!.Invoke(window, null);
                    if (pages.Any(name => views.Contains(Key(name))))
                        throw new Exception("Background refresh allocated an unopened page");
                    Console.WriteLine("PASS compact startup and background events leave six optional pages uncreated");

                    var expected = new Dictionary<string, string>()
                    {
                        ["Settings"] = "MusicSwitch", ["Look"] = "SizeSlider",
                        ["Lyrics"] = "SourceChips", ["Update"] = "UpdateVersion",
                        ["Shelf"] = "ShelfTiles", ["Weather"] = "WeatherHours"
                    };
                    var opened = new Dictionary<string, FrameworkElement>();
                    foreach (var name in new[] { "Settings", "Lyrics", "Settings", "Update", "Settings", "Look", "Shelf", "Weather", "Shelf", "Look" })
                    {
                        var key = Key(name);
                        morph.Invoke(window, [key]);
                        await Task.Delay(350);
                        var card = (FrameworkElement)views[key]!;
                        if (!card.IsVisible || card.Opacity <= 0 || card.FindName(expected[name]) == null)
                            throw new Exception("Lazy page did not render or resolve names: " + name);
                        if (!opened.TryAdd(name, card) && !ReferenceEquals(opened[name], card))
                            throw new Exception("Reopening created a duplicate page: " + name);
                        foreach (var unopened in pages.Except(opened.Keys))
                            if (views.Contains(Key(unopened))) throw new Exception(name + " also created " + unopened);
                    }
                    Console.WriteLine("PASS all optional pages open, resolve names and reuse their view on return");
                    if (opened["Look"].FindName("SizeSlider") is not Scrubber size || size.Value != Settings.Scale)
                        throw new Exception("Appearance did not load persisted scale");
                    var sources = (System.Windows.Controls.Primitives.UniformGrid)opened["Lyrics"].FindName("SourceChips");
                    for (int i = 0; i < sources.Children.Count; i++)
                        if (((System.Windows.Controls.Primitives.ToggleButton)sources.Children[i]).IsChecked !=
                            Settings.LyricSources.HasFlag((LyricSource)(1 << i)))
                            throw new Exception("Lyrics page did not load source selection");
                    if (opened["Update"].FindName("UpdateNotesText") is not System.Windows.Controls.TextBlock notes ||
                        !notes.Text.Contains("Offline test note") ||
                        opened["Settings"].FindName("UpdateText") is not System.Windows.Controls.TextBlock badge ||
                        badge.Text != "v1.7.9")
                        throw new Exception("Lazy update controls did not pick up the prior background result");
                    Console.WriteLine("PASS persisted settings and background update state hydrate on first open");
                    var activityKey = Key("Activities");
                    morph.Invoke(window, [activityKey]);
                    type.GetMethod("ApplyActivityRows", Hidden)!.Invoke(window,
                        [new LiveTask[] { new("Synthetic file", "Test only", "45%", 45) }]);
                    await Task.Delay(350);
                    if (views[activityKey] is not ActivitiesView activity || !activity.IsVisible || activity.Tasks.Children.Count != 1
                        || type.GetField("_activityReader", Hidden)!.GetValue(window) != null)
                        throw new Exception("Activity preview failed or started reading user files");
                    Console.WriteLine("PASS opt-in activity panel renders synthetic rows without scanning user data");

                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--karaoke"))
                {
                    await KaraokeProbe.Run(window, views, morph, voice.GetType());
                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--visual-port"))
                {
                    await VisualPortProbe.Run(window, views, morph, voice.GetType());
                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--weather-parity"))
                {
                    var weather = (WeatherService)type.GetField("_weather", Hidden)!.GetValue(window)!;
                    var weatherView = Enum.Parse(voice.GetType(), "Weather");
                    morph.Invoke(window, [weatherView]);
                    await Task.Delay(350);
                    var page = (FrameworkElement)views[weatherView]!;
                    var snow = new WeatherService.Report(-9, -15, 3, Sky.Snow, false,
                        Enumerable.Range(17, 5).Select(hour => new WeatherService.Hour(hour, hour < 19 ? -9 : -10, Sky.Snow, false)).ToArray());
                    var setNow = typeof(WeatherService).GetProperty(nameof(WeatherService.Now))!;
                    setNow.SetValue(weather, snow);
                    var sync = type.GetMethod("SyncWeather", Hidden)!;
                    sync.Invoke(window, null);
                    var icon = (Icon)page.FindName("WeatherIcon");
                    var hours = (System.Windows.Controls.Panel)page.FindName("WeatherHours");
                    var note = (FrameworkElement)page.FindName("WeatherNote");
                    var feels = (System.Windows.Controls.TextBlock)page.FindName("WeatherFeels");
                    if (icon.Fill is not SolidColorBrush { Color: var snowColor } || snowColor != Colors.White ||
                        icon.Kind != Glyph.Snow || page.FindName("WeatherSpark") != null ||
                        window.FindName("WeatherGlow") != null || hours.Children.Count != 5 ||
                        !feels.Text.EndsWith("15°", StringComparison.Ordinal) || note.IsVisible)
                        throw new Exception("Weather differs from the original snow card: icon, chart, glow or forecast text");
                    foreach (System.Windows.Controls.StackPanel hour in hours.Children)
                        if (hour.Children[1] is not Icon { Kind: Glyph.Snow, Fill: SolidColorBrush { Color: var tint } } ||
                            tint != Colors.White)
                            throw new Exception("Forecast snow icon is not using the original white fill");
                    if (page.Height != 228)
                        throw new Exception("The weather page still reserves extra space");
                    double snowHeight = page.Height;
                    setNow.SetValue(weather, snow with { Sky = Sky.Clear });
                    sync.Invoke(window, null);
                    if (icon.Kind != Glyph.Sun || (icon.Fill as SolidColorBrush)?.Color == Colors.White || page.Height != snowHeight)
                        throw new Exception("Sun no longer uses the original warm tint or changed the page height");
                    setNow.SetValue(weather, null);
                    sync.Invoke(window, null);
                    if (!note.IsVisible || hours.IsVisible)
                        throw new Exception("Weather empty state shows stale hours");
                    var ticker = (DispatcherTimer)type.GetField("_ticker", Hidden)!.GetValue(window)!;
                    if (ticker.Interval.TotalMilliseconds != 500)
                        throw new Exception($"Idle clock is not using the upstream interval: {ticker.Interval}");
                    morph.Invoke(window, [Enum.Parse(voice.GetType(), "Karaoke")]);
                    if (ticker.Interval.TotalMilliseconds != 100)
                        throw new Exception($"Active lyrics clock is not using the upstream interval: {ticker.Interval}");
                    Console.WriteLine($"PASS original weather appearance ({snowHeight:F0} DIPs) and 500/100 ms idle/lyrics cadence");
                    if (!Environment.GetCommandLineArgs().Contains("--bass-preview"))
                    {
                        finished = true;
                        app.Shutdown();
                        return;
                    }
                }
                if (Environment.GetCommandLineArgs().Contains("--playback-parity"))
                {
                    await PlaybackParityProbe.Run(window, voice.GetType());
                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--companion-reopen"))
                {
                    await CompanionProbe.Run(window, morph, voice.GetType());
                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--bass-preview"))
                {
                    const BindingFlags settingsPrivate = BindingFlags.Static | BindingFlags.NonPublic;
                    var voiceEars = typeof(Settings).GetField("_discordBassEarsOnly", settingsPrivate)!;
                    var musicEars = typeof(Settings).GetField("_musicBassEarsOnly", settingsPrivate)!;
                    var musicSmall = typeof(Settings).GetField("_musicSmallEars", settingsPrivate)!;
                    var voiceSmall = typeof(Settings).GetField("_discordSmallEars", settingsPrivate)!;
                    musicSmall.SetValue(null, false);
                    voiceSmall.SetValue(null, false);
                    voiceEars.SetValue(null, false);
                    musicEars.SetValue(null, false);
                    var showBass = type.GetMethod("ShowIdleBass", Hidden)!;
                    showBass.Invoke(window, [false]); // Isolate from the account's live persisted switch without changing it.
                    if (type.GetField("_idleBass", Hidden)!.GetValue(window) != null)
                        throw new Exception("Disabled Bass retained a visual");
                    showBass.Invoke(window, [true]);
                    var idle = views.Keys.Cast<object>().Single(k => k.ToString() == "Idle");
                    morph.Invoke(window, [idle]);
                    await Task.Delay(350);
                    var mascot = (BassMascot)type.GetField("_idleBass", Hidden)!.GetValue(window)!;
                    var poseField = typeof(BassMascot).GetField("_pose", Hidden)!;
                    var applyIdleShape = type.GetMethod("ApplyShape", Hidden)!;
                    var top = (Spring)type.GetField("_topGap", Hidden)!.GetValue(window)!;
                    double savedTop = top.Target;
                    top.Snap(8);
                    type.GetField("_hovered", Hidden)!.SetValue(window, false);
                    type.GetMethod("AimBass", Hidden)!.Invoke(window, null);
                    foreach (string springName in new[] { "_width", "_height", "_bassShown", "_bassClock", "_scale", "_offsetY" })
                    {
                        var spring = (Spring)type.GetField(springName, Hidden)!.GetValue(window)!;
                        spring.Snap(spring.Target);
                    }
                    applyIdleShape.Invoke(window, null);
                    window.UpdateLayout();
                    applyIdleShape.Invoke(window, null);
                    var idlePill = (Rect)type.GetField("_pillRect", Hidden)!.GetValue(window)!;
                    var idleInk = MascotInk(mascot);
                    if (window.IdleClock.Opacity > .03 || !mascot.IsVisible || mascot.IsHitTestVisible ||
                        mascot.Parent != window.BassLayer || Math.Abs(idlePill.Width - 118) > 2 ||
                        idleInk.Top >= idlePill.Top - 3 ||
                        !RendersTintedEarsAboveRim(window, idleInk, idlePill, RimTint.Blue))
                        throw new Exception($"Quiet Bass: bounds={idleInk}; pill={idlePill}; clock={window.IdleClock.Opacity:F2}; shown={mascot.IsVisible}; blue={RendersTintedEarsAboveRim(window, idleInk, idlePill, RimTint.Blue)}");
                    var hover = type.GetField("_hovered", Hidden)!;
                    var aim = type.GetMethod("AimBass", Hidden)!;
                    var gazeClock = (Spring)type.GetField("_bassClock", Hidden)!.GetValue(window)!;
                    hover.SetValue(window, true);
                    aim.Invoke(window, null);
                    gazeClock.Snap(gazeClock.Target);
                    applyIdleShape.Invoke(window, null);
                    if (window.IdleClock.Opacity < .98 || ((BassMascot.Pose)poseField.GetValue(mascot)!).Clock < .98)
                        throw new Exception("Hover did not reveal the clock and move Bass right");
                    hover.SetValue(window, false);
                    aim.Invoke(window, null);
                    gazeClock.Snap(0);
                    var tick = type.GetMethod("TickBass", Hidden)!;
                    double nap = (double)type.GetField("_napAt", Hidden)!.GetValue(window)!;
                    if (SystemParameters.ClientAreaAnimation && !Settings.Economy)
                    {
                        tick.Invoke(window, [nap - 1.2]);
                        if (((BassGesture)type.GetField("_gesture", Hidden)!.GetValue(window)!).Action != BassGesture.Kind.Yawn)
                            throw new Exception("Quiet Bass skipped the original yawn before his nap");
                    }
                    tick.Invoke(window, [nap + 1]);
                    if (((Spring)type.GetField("_bassSleep", Hidden)!.GetValue(window)!).Target != 1)
                        throw new Exception("Quiet Bass did not fall asleep");
                    top.Snap(savedTop);
                    applyIdleShape.Invoke(window, null);
                    Console.WriteLine("PASS quiet Bass spans the island, reveals the clock on hover, yawns and falls asleep");
                    var media = views.Keys.Cast<object>().Single(k => k.ToString() == "Media");
                    var look = Enum.Parse(voice.GetType(), "Look");
                    var dancing = type.GetField("_musicBass", Hidden)!;
                    morph.Invoke(window, [media]);
                    type.GetMethod("SyncEq", Hidden)!.Invoke(window, null);
                    await Task.Delay(350);
                    if (dancing.GetValue(window) is not BassMascot musicBass)
                        throw new Exception("Missing compact music Bass");
                    ((Spring)type.GetField("_bassSleep", Hidden)!.GetValue(window)!).Snap(0);
                    var topGap = (Spring)type.GetField("_topGap", Hidden)!.GetValue(window)!;
                    double savedGap = topGap.Target;
                    var applyShape = type.GetMethod("ApplyShape", Hidden)!;
                    topGap.Snap(8);
                    applyShape.Invoke(window, null);
                    window.UpdateLayout();
                    applyShape.Invoke(window, null);
                    var musicInk = MascotInk(musicBass);
                    if (((BassMascot.Pose)poseField.GetValue(musicBass)!).Gap > 8.21)
                        throw new Exception("Music ears did not restore the preview.11 geometry");
                    var eqLoop = (FrameLoop)type.GetField("_eqLoop", Hidden)!.GetValue(window)!;
                    if (typeof(FrameLoop).GetProperty("UsesWallClock", Hidden)?.GetValue(eqLoop) is not true)
                        throw new Exception("Music loop is not using the upstream stopwatch clock");
                    Rect silhouette = musicBass.TransformToAncestor(window.Island).TransformBounds(musicInk);
                    var pillRect = (Rect)type.GetField("_pillRect", Hidden)!.GetValue(window)!;
                    if (silhouette.Top > pillRect.Top - 1 || silhouette.Left < pillRect.Right - 78)
                        throw new Exception($"Bass ears do not peek above the music rim: top={silhouette.Top:F1}, rim={pillRect.Top:F1}");

                    CheckEarRegion(window, musicBass, (BassMascot.Pose)poseField.GetValue(musicBass)!);
                    var musicAccent = window.Eq.Fill;
                    musicAccent.BeginAnimation(SolidColorBrush.ColorProperty, null);
                    musicAccent.Color = Colors.OrangeRed;
                    if (!ReferenceEquals(musicBass.Meter?.Fill, musicAccent))
                        throw new Exception("Music Bass is not using the live accent brush");

                    var ear = (MatrixTransform)typeof(BassMascot).GetField("_leftEar", Hidden)!.GetValue(musicBass)!;
                    var otherEar = (MatrixTransform)typeof(BassMascot).GetField("_rightEar", Hidden)!.GetValue(musicBass)!;
                    var low = new float[SpectrumAnalyzer.Bands];
                    low[0] = 1;
                    window.Eq.Bars = window.Eq.Bars;
                    _ = MascotInk(musicBass);
                    double weak = ear.Matrix.M22, otherWeak = otherEar.Matrix.M22;
                    window.Eq.Tick(low, 0, true, 0, .05);
                    _ = MascotInk(musicBass);
                    if (ear.Matrix.M22 <= weak || Math.Abs(otherEar.Matrix.M22 - otherWeak) > .001)
                        throw new Exception("Bass-only signal should move just the low-frequency ear");
                    window.Eq.Bars = window.Eq.Bars;
                    var high = new float[SpectrumAnalyzer.Bands];
                    high[^1] = 1;
                    window.Eq.Tick(high, 0, true, 0, .05);
                    _ = MascotInk(musicBass);
                    if (Math.Abs(ear.Matrix.M22 - weak) > .001 || otherEar.Matrix.M22 <= otherWeak)
                        throw new Exception("Treble-only signal should move just the high-frequency ear");
                    var levels = (double[])typeof(Equalizer).GetField("_levels", Hidden)!.GetValue(window.Eq)!;
                    Array.Fill(levels, .9);
                    // Check the accent independently of the clock-driven greeting, blink or track shake.
                    musicBass.Place(musicBass.CurrentPose with { Gesture = default, Blink = 0, Smile = 0, Sleep = 0 });
                    musicBass.Dance(new BassRhythm.Frame(.4, .4));
                    var dancingInk = musicBass.TransformToAncestor(window.Island).TransformBounds(MascotInk(musicBass));

                    if (ear.Matrix.M22 <= weak + .10 || Math.Abs(ear.Matrix.M12) > .001 ||
                        BassMascot.EyeBarHeight(11, 1, 0, 1) != 3 ||
                        BassMascot.EyeBarHeight(11, 1, 1, 1) != 14)
                        throw new Exception("Strong and weak bands no longer move the ear and eye bars like the upstream equations");
                    musicAccent.Color = Colors.SpringGreen;
                    window.UpdateLayout();
                    if (!RendersTintedEarsAboveRim(window, dancingInk, pillRect, RimTint.Green))
                        throw new Exception("Playing Bass ears did not update to the green accent above the rim");
                    musicBass.Dance(default);
                    Array.Clear(levels);

                    topGap.Snap(0);
                    applyShape.Invoke(window, null);
                    window.UpdateLayout();
                    if (musicBass.TranslatePoint(new Point(0, musicInk.Top), window).Y < 0)
                        throw new Exception("Music Bass ears are cut off at zero screen gap");
                    topGap.Snap(savedGap);
                    applyShape.Invoke(window, null);
                    bool musicPixels = DrawsMascot(musicBass) && musicInk.Width >= 42 && musicInk.Height >= 17 && musicInk.Y >= 1 &&
                        musicInk.Y + musicInk.Height < musicBass.ActualHeight;
                    if (musicBass.RenderTransform.Value != Matrix.Identity || window.LyricBox.Margin.Right != 65)
                        throw new Exception("Compact music rescaled Bass or did not reserve the lyrics gap");
                    if (!musicBass.IsVisible || window.Eq.IsVisible || musicBass.IsHitTestVisible || !musicPixels)
                        throw new Exception($"Bass not drawn in compact music: visible={musicBass.IsVisible}, eq={window.Eq.IsVisible}, hit={musicBass.IsHitTestVisible}, pixels={musicPixels}, size={musicBass.RenderSize}, pose={typeof(BassMascot).GetField("_pose", Hidden)!.GetValue(musicBass)}, parent={window.Shared.Visibility}, x={System.Windows.Controls.Canvas.GetLeft(musicBass)}, y={System.Windows.Controls.Canvas.GetTop(musicBass)}");
                    Console.WriteLine("PASS both ears follow changing music accents above the rim; zero gap tucks them in");
                    var rows = type.GetMethod("ApplyActivityRows", Hidden)!;
                    rows.Invoke(window, [new LiveTask[] { new("7-Zip", "Synthetic archive", "45%", 45) }]);
                    applyShape.Invoke(window, null);
                    if (musicBass.IsVisible || !window.ActivityHit.IsVisible)
                        throw new Exception("Bass obscured the active operation badge");
                    rows.Invoke(window, [Array.Empty<LiveTask>()]);
                    ((Spring)type.GetField("_bassShown", Hidden)!.GetValue(window)!).Snap(1);
                    applyShape.Invoke(window, null);
                    if (!musicBass.IsVisible || window.ActivityHit.IsVisible)
                        throw new Exception("Bass did not return after the operation finished");
                    var rhythm = new BassRhythm();
                    rhythm.Advance(.80, .02);
                    if (rhythm.Advance(.85, .02).Nod <= 0)
                        throw new Exception("Synthetic bass beat did not create an animation");
                    var toast = Enum.Parse(voice.GetType(), "Toast");
                    morph.Invoke(window, [toast]);
                    await Task.Delay(350);
                    var toastPill = (Rect)type.GetField("_pillRect", Hidden)!.GetValue(window)!;
                    if (Math.Abs(toastPill.Height - 68) > 2 || Math.Abs(toastPill.Width - 340) > 2 ||
                        window.ToastTitle.FontSize != 14 || window.ToastArtist.FontSize != 12 || window.Art.ShowRim ||
                        !window.ToastTitle.IsVisible || !window.ToastArtist.IsVisible)
                        throw new Exception($"Track notification did not match the upstream card: {toastPill}");
                    morph.Invoke(window, [look]);
                    await Task.Delay(350);
                    var lookPage = (FrameworkElement)views[look]!;
                    var settingsSlot = (System.Windows.Controls.Panel)lookPage.FindName("BassPreviewSlot");
                    if (settingsSlot.Children.OfType<System.Windows.Controls.Viewbox>().SingleOrDefault()?.Child is not BassMascot { IsVisible: true } ||
                        musicBass.IsVisible)
                        throw new Exception("Enabled Bass did not show a preview by its setting");
                    var musicSegments = (Segments)lookPage.FindName("MusicEarSegments");
                    var musicToggle = (Toggle)lookPage.FindName("MusicBassToggle");
                    if (musicToggle.Parent != settingsSlot.Parent || musicSegments.Parent == settingsSlot.Parent ||
                        musicSegments.Labels != "Выкл|Мал.|Бол.")
                        throw new Exception("Music Bass switch, preview, or separate rim ears selector is missing");
                    if (!DrawsMascot((BassMascot)settingsSlot.Children.OfType<System.Windows.Controls.Viewbox>().Single().Child))
                        throw new Exception("The Bass settings preview is blank");
                    morph.Invoke(window, [voice]);
                    type.GetMethod("SyncEq", Hidden)!.Invoke(window, null);
                    await Task.Delay(350);
                    if (mascot.IsVisible || musicBass.IsVisible)
                        throw new Exception("Mascot interfered with voice layout");
                    type.GetMethod("ShowIdleBass", Hidden)!.Invoke(window, [false]);
                    applyShape.Invoke(window, null);
                    if (window.BassLayer.Children.Contains(mascot) || window.IdleClock.Opacity < .98)
                        throw new Exception("Disabling did not restore original clock");
                    if (dancing.GetValue(window) != null || settingsSlot.Children.Count != 0)
                        throw new Exception("Disabling did not remove the other Bass visuals");
                    Console.WriteLine($"PASS compact music Bass fills {musicInk.Width:F0}×{musicInk.Height:F0} DIPs at native size, with a separate lyrics margin");

                    var voiceCompact = Enum.Parse(voice.GetType(), "Voice");
                    var discordBass = type.GetMethod("ShowDiscordBass", Hidden)!;
                    discordBass.Invoke(window, [false]);
                    morph.Invoke(window, [voiceCompact]);
                    await Task.Delay(350);
                    double plainWidth = window.VoiceView.Width;
                    int avatars = window.VoiceAvatars.Children.Count;
                    if (window.VoiceBassSlot.IsVisible) throw new Exception("Discord Bass is visible while disabled");
                    discordBass.Invoke(window, [true]);
                    await Task.Delay(550);
                    var callBass = window.BassLayer.Children.OfType<BassMascot>().Single();
                    var avatarBounds = window.VoiceAvatars.TransformToAncestor(window.VoiceView).TransformBounds(
                        new Rect(window.VoiceAvatars.RenderSize));
                    var bassBounds = window.VoiceBassSlot.TransformToAncestor(window.VoiceView).TransformBounds(
                        new Rect(window.VoiceBassSlot.RenderSize));
                    if (!window.VoiceBassSlot.IsVisible || !DrawsMascot(callBass) || callBass.IsHitTestVisible ||
                        window.VoiceView.Width < plainWidth + 65 || window.VoiceAvatars.Children.Count != avatars ||
                        avatarBounds.Right > bassBounds.Left)
                        throw new Exception("Discord Bass overlaps or replaces call avatars");
                    var darkAvatar = AvatarBitmap(Color.FromRgb(16, 8, 24), Color.FromRgb(27, 24, 34));
                    var brightAvatar = AvatarBitmap(Colors.SpringGreen, Colors.LimeGreen);
                    var avatarGradient = typeof(CoverPalette).GetMethod("AvatarGradient", BindingFlags.Static | BindingFlags.NonPublic)
                        ?? throw new Exception("Discord Bass has no avatar gradient");
                    var dark = (LinearGradientBrush)avatarGradient.Invoke(null, [darkAvatar])!;
                    var bright = (LinearGradientBrush)avatarGradient.Invoke(null, [brightAvatar])!;
                    if (!dark.GradientStops.All(s => s.Color.B > s.Color.R) ||
                        !bright.GradientStops.All(s => s.Color.G > s.Color.R) ||
                        bright.GradientStops.Select(s => s.Color).Distinct().Count() < 2)
                        throw new Exception("Bright avatar and dark fallback did not produce different usable gradients");
                    var avatarSetter = type.GetMethod("ApplyDiscordBassAvatar", Hidden)
                        ?? throw new Exception("Discord Bass avatar gradient is not wired to the call mascot");
                    avatarSetter.Invoke(window, [brightAvatar]);
                    foreach (var mode in new[] { voiceCompact, voice })
                    {
                        morph.Invoke(window, [mode]);
                        await Task.Delay(550);
                        topGap.Snap(8);
                        applyShape.Invoke(window, null);
                        window.UpdateLayout();
                        applyShape.Invoke(window, null);
                        var layer = window.Island.Children.OfType<System.Windows.Controls.Canvas>()
                            .FirstOrDefault(c => c.Children.OfType<BassMascot>().Any(b => b.IsVisible));
                        var liveBass = layer?.Children.OfType<BassMascot>().Single(b => b.IsVisible);
                        if (liveBass is null || liveBass.IsHitTestVisible)
                            throw new Exception($"Missing unclipped Bass layer for {mode}");
                        var callInk = liveBass.TransformToAncestor(window.Island).TransformBounds(MascotInk(liveBass));
                        var callRim = (Rect)type.GetField("_pillRect", Hidden)!.GetValue(window)!;
                        if (callInk.Top >= callRim.Top - 3 || !RendersTintedEarsAboveRim(window, callInk, callRim, RimTint.Green, liveBass))
                            throw new Exception($"Avatar-tinted ears do not peek above the rim in {mode}");
                    }
                    var bigInk = callBass.TransformToAncestor(window.Island).TransformBounds(MascotInk(callBass));
                    var bigCallPill = (Rect)type.GetField("_pillRect", Hidden)!.GetValue(window)!;
                    var callPose = (BassMascot.Pose)poseField.GetValue(callBass)!;
                    if (callPose.Pill.Width > 100 || bigInk.Width > bigCallPill.Width * .35)
                        throw new Exception("Ordinary Discord Bass ears should stay next to the face");
                    if (callBass.FaceScale < 1.3 || bigInk.Width < 58 || window.VoiceChannelName.MaxWidth > 200 ||
                        window.BassLayer.Children.OfType<BassMascot>().Single().IsHitTestVisible)
                        throw new Exception("Expanded call does not leave a separate Bass slot");
                    avatarSetter.Invoke(window, [darkAvatar]);
                    var expandedBass = window.BassLayer.Children.OfType<BassMascot>().Single();
                    var fallbackInk = expandedBass.TransformToAncestor(window.Island).TransformBounds(MascotInk(expandedBass));
                    if (!RendersTintedEarsAboveRim(window, fallbackInk,
                        (Rect)type.GetField("_pillRect", Hidden)!.GetValue(window)!, RimTint.Blue, expandedBass))
                        throw new Exception("Dark avatar did not render the blue fallback");
                    morph.Invoke(window, [Enum.Parse(voice.GetType(), "DiscordVoice")]);
                    await Task.Delay(420);
                    var discordPreview = window.DiscordBassPreviewSlot.Children.OfType<System.Windows.Controls.Viewbox>()
                        .SingleOrDefault()?.Child as BassMascot;
                    if (discordPreview == null || !discordPreview.IsVisible || !DrawsMascot(discordPreview) ||
                        !ReferenceEquals(discordPreview.Tint, callBass.Tint) ||
                        window.DiscordBassPreviewSlot.Parent != window.DiscordBassToggle.Parent ||
                        window.DiscordEarSegments.Parent == window.DiscordBassPreviewSlot.Parent ||
                        window.DiscordEarSegments.Labels != "Выкл|Мал.|Бол.")
                        throw new Exception("Discord settings are missing the separate controls or tinted preview");
                    Console.WriteLine("PASS both settings separate the cat toggle and ear mode, with an in-row preview");
                    // Exercise both companion formats from a real WPF call layout with local demo input.
                    foreach (var flag in new[] { "_discordEnabled", "_discordVoice", "_discordMusicBubble", "_music" })
                        typeof(Settings).GetField(flag, settingsPrivate)!.SetValue(null, true);
                    var preferredMusic = typeof(Settings).GetField("_discordMusicState", settingsPrivate)!;
                    var previewMedia = (MediaService)type.GetField("_media", Hidden)!.GetValue(window)!;
                    previewMedia.SetPreviewTrack("Test track");
                    typeof(MediaService).GetProperty(nameof(MediaService.IsPlaying))!.SetValue(previewMedia, true);
                    type.GetField("_lastPlayedAt", Hidden)!.SetValue(window, DateTime.UtcNow);
                    showBass.Invoke(window, [true]);
                    var shapeTargets = type.GetMethod("UpdateTargets", Hidden)!;
                    foreach (var state in new[] { DiscordMusicState.Normal, DiscordMusicState.Compact })
                    {
                        preferredMusic.SetValue(null, (int)state);
                        morph.Invoke(window, [state == DiscordMusicState.Normal ? voice : voiceCompact]);
                        shapeTargets.Invoke(window, null);
                        await Task.Delay(650);
                        var expected = state == DiscordMusicState.Normal ? "BottomMusicBassLayer" : "SideMusicBassLayer";
                        var musicLayer = window.FindName(expected) as System.Windows.Controls.Canvas;
                        var companion = musicLayer?.Children.OfType<BassMascot>().SingleOrDefault();
                        if (companion == null || !companion.IsVisible || !DrawsMascot(companion) ||
                            companion.IsHitTestVisible || !callBass.IsVisible || ReferenceEquals(companion, callBass) ||
                            !ReferenceEquals(companion.Meter?.Fill, window.Eq.Fill))
                            throw new Exception($"Music and Discord Bass must be independently visible in {state}");
                        var cover = state == DiscordMusicState.Normal ? window.NormalCoverBox : window.BubbleCoverBox;
                        Rect coverBounds = cover.TransformToAncestor(window).TransformBounds(new Rect(cover.RenderSize));
                        Rect companionInk = companion.TransformToAncestor(window).TransformBounds(MascotInk(companion));
                        if (coverBounds.Right >= companionInk.Left)
                            throw new Exception($"Bass covers the album art in {state}");
                        if (state == DiscordMusicState.Normal && (window.NormalLyricBox.Margin.Right != 81 ||
                            window.NormalMusicInfo.Margin.Right != 81 || window.NormalEq.IsVisible))
                            throw new Exception("Separate music lyrics or title still uses the Bass slot");
                        var pointer = type.GetMethod("TrackCompanionBassPointer", Hidden)!;
                        bool below = state == DiscordMusicState.Normal;
                        double mouseX = (below ? window.BottomMusic.Width : window.BubbleMusic.Width) * .8;
                        pointer.Invoke(window, [below, mouseX]);
                        var companionGaze = (Spring)type.GetField("_companionBassGaze", Hidden)!.GetValue(window)!;
                        companionGaze.Snap(companionGaze.Target);
                        await Task.Delay(100);
                        applyShape.Invoke(window, null);
                        var hoveredBass = (BassMascot.Pose)poseField.GetValue(companion)!;
                        if (hoveredBass.Gaze < .45 || hoveredBass.Sleep > .01 ||
                            (SystemParameters.ClientAreaAnimation && !Settings.Economy && hoveredBass.Smile <= .1))
                            throw new Exception($"Bass did not wake, follow the cursor and greet in the {state} companion");
                        pointer.Invoke(window, [below, null]);
                        applyShape.Invoke(window, null);
                        if (((BassMascot.Pose)poseField.GetValue(companion)!).Gaze != 0)
                            throw new Exception("Companion gaze did not clear on pointer leave");
                    }
                    // Ears-only modes must preserve the layout of the other island.
                    voiceEars.SetValue(null, true);
                    discordBass.Invoke(window, [false]);
                    preferredMusic.SetValue(null, (int)DiscordMusicState.Normal);
                    shapeTargets.Invoke(window, null);
                    await Task.Delay(650);
                    var bottomLayer = (System.Windows.Controls.Canvas)window.FindName("BottomMusicBassLayer");
                    var bottomMusicBass = bottomLayer.Children.OfType<BassMascot>().Single();
                    var voicePose = (BassMascot.Pose)poseField.GetValue(callBass)!;
                    var musicPose = (BassMascot.Pose)poseField.GetValue(bottomMusicBass)!;
                    if (!callBass.IsVisible || !voicePose.EarsOnly || window.VoiceBassSlot.IsVisible ||
                        MascotInk(callBass).Bottom > voicePose.Pill.Top + 2.5 || // A full-height shell stroke spills about 2.3 DIPs into the rim.
                        !bottomMusicBass.IsVisible || musicPose.EarsOnly || window.NormalLyricBox.Margin.Right != 81)
                        throw new Exception($"Discord ears-only layout: visible={callBass.IsVisible}, ears={voicePose.EarsOnly}, slot={window.VoiceBassSlot.IsVisible}, overdraw={MascotInk(callBass).Bottom - voicePose.Pill.Top:F2}, companion={bottomMusicBass.IsVisible}/{musicPose.EarsOnly}, lyrics={window.NormalLyricBox.Margin.Right}");

                    voiceEars.SetValue(null, false);
                    musicEars.SetValue(null, true);
                    discordBass.Invoke(window, [true]);
                    showBass.Invoke(window, [false]);
                    if (type.GetField("_idleBass", Hidden)!.GetValue(window) != null)
                        throw new Exception("Music ears-only should not create a quiet-mode cat");
                    await Task.Delay(550);
                    musicPose = (BassMascot.Pose)poseField.GetValue(bottomMusicBass)!;
                    if (!bottomMusicBass.IsVisible || !musicPose.EarsOnly || musicPose.Pill.Width < 200 ||
                        window.NormalLyricBox.Margin.Right != 41 || !callBass.IsVisible ||
                        ((BassMascot.Pose)poseField.GetValue(callBass)!).EarsOnly)
                        throw new Exception("Music ears did not span the companion island independently of the call");
                    double soloGap = topGap.Target;
                    musicSmall.SetValue(null, true);
                    topGap.Snap(24);
                    applyShape.Invoke(window, null);
                    window.UpdateLayout();
                    applyShape.Invoke(window, null);
                    var smallCompanion = (BassMascot.Pose)poseField.GetValue(bottomMusicBass)!;
                    if (Settings.MusicEarMode != BassEarMode.Small || Settings.DiscordSmallEars ||
                        !smallCompanion.EarsOnly || smallCompanion.Gap != 8.2 || smallCompanion.Pill.Width != musicPose.Pill.Width)
                        throw new Exception("Small companion music ears changed voice settings or didn't retain the full span");
                    CheckEarRegion(window, bottomMusicBass, smallCompanion, smallCompanion.Pill.Width / 2);
                    musicSmall.SetValue(null, false);
                    morph.Invoke(window, [media]);
                    await Task.Delay(550);
                    var fullMusic = (BassMascot)dancing.GetValue(window)!;
                    type.GetField("_gesture", Hidden)!.SetValue(window, default(BassGesture));
                    type.GetField("_blinkAt", Hidden)!.SetValue(window, -1d);
                    type.GetField("_greetAt", Hidden)!.SetValue(window, -1d);
                    ((Spring)type.GetField("_bassSleep", Hidden)!.GetValue(window)!).Snap(0);
                    foreach (double configuredGap in new[] { 0d, 8d, 24d })
                    {
                        topGap.Snap(configuredGap);
                        applyShape.Invoke(window, null);
                        var soloPose = (BassMascot.Pose)poseField.GetValue(fullMusic)!;
                        var soloInk = MascotInk(fullMusic);
                        var soloScreenInk = fullMusic.TransformToAncestor(window).TransformBounds(soloInk);
                        var rim = window.Island.TransformToAncestor(window).Transform(soloPose.Pill.TopLeft);
                        if (soloPose.Gap < musicPose.Gap - .1 || soloPose.Gap < 19.5 ||
                            soloInk.IsEmpty || soloPose.Pill.Top - soloInk.Top < 9 ||
                            soloScreenInk.Top < 0 || rim.Y < configuredGap - .1)
                            throw new Exception($"Solo music ears are smaller than companion ears or clipped at gap {configuredGap}: room={soloPose.Gap:F1}, companion={musicPose.Gap:F1}, ink={soloInk}");
                        if (configuredGap == 8)
                        {

                            var savedTint = fullMusic.Tint;
                            try
                            {
                                fullMusic.Tint = Brushes.LimeGreen;
                                window.UpdateLayout();
                                Rect inkInIsland = fullMusic.TransformToAncestor(window.Island).TransformBounds(soloInk);
                                if (!RendersTintedEarsAboveRim(window, inkInIsland, soloPose.Pill, RimTint.Green))
                                    throw new Exception("Both wide solo music ears must actually render above the rim");
                            }
                            finally { fullMusic.Tint = savedTint; }
                        }
                        CheckEarRegion(window, fullMusic, soloPose, soloPose.Pill.Left + soloPose.Pill.Width / 2);
                    }
                    Console.WriteLine("PASS solo ears match the lower companion headroom; both render above the rim at the default gap");
                    topGap.Snap(soloGap);
                    applyShape.Invoke(window, null);
                    var fullMusicPose = (BassMascot.Pose)poseField.GetValue(fullMusic)!;
                    if (!fullMusic.IsVisible || !fullMusicPose.EarsOnly || fullMusicPose.Pill.Width < 190 ||
                        MascotInk(fullMusic).Bottom > fullMusicPose.Pill.Top + 2.5 || window.LyricBox.Margin.Right != 41)
                        throw new Exception($"Solo music ear layout: visible={fullMusic.IsVisible}, ear-only={fullMusicPose.EarsOnly}, width={fullMusicPose.Pill.Width:F1}, stroke={MascotInk(fullMusic).Bottom - fullMusicPose.Pill.Top:F2}, lyrics={window.LyricBox.Margin.Right}");

                    topGap.Snap(0);
                    musicSmall.SetValue(null, true);
                    applyShape.Invoke(window, null);
                    window.UpdateLayout();
                    applyShape.Invoke(window, null);
                    var smallSolo = (BassMascot.Pose)poseField.GetValue(fullMusic)!;
                    if (smallSolo.Gap is < 8 or > 8.3 || MascotInk(fullMusic).Height >= 9)
                        throw new Exception("Small solo ears have the wrong size");
                    CheckEarRegion(window, fullMusic, smallSolo, smallSolo.Pill.Left + smallSolo.Pill.Width / 2);

                    voiceEars.SetValue(null, true);
                    voiceSmall.SetValue(null, true);
                    discordBass.Invoke(window, [false]);
                    foreach (var callView in new[] { voiceCompact, voice })
                    {
                        morph.Invoke(window, [callView]);
                        await Task.Delay(425);
                        var smallVoice = (BassMascot.Pose)poseField.GetValue(callBass)!;
                        if (!callBass.IsVisible || Settings.DiscordEarMode != BassEarMode.Small ||
                            !smallVoice.EarsOnly || smallVoice.Gap is < 6.2 or > 6.3 || window.VoiceBassSlot.IsVisible)
                            throw new Exception($"Small Discord ears have the wrong size or reserve a face slot in {callView}: {smallVoice.Gap}");
                        CheckEarRegion(window, callBass, smallVoice, smallVoice.Pill.Left + smallVoice.Pill.Width / 2);
                    }
                    Console.WriteLine("PASS small ears in solo music, companion music and both Discord layouts; native gap passes input");
                    voiceEars.SetValue(null, false);
                    voiceSmall.SetValue(null, false);
                    musicSmall.SetValue(null, false);
                    topGap.Snap(soloGap);
                    discordBass.Invoke(window, [true]);

                    var voiceMotion = new DiscordBassMotion();
                    voiceMotion.Aim(0, true, false, false);
                    if (!voiceMotion.Tick(24, true) || voiceMotion.Gesture(24.8).Yawn <= 0 ||
                        !voiceMotion.Tick(27, true) || voiceMotion.Sleep.Target != 1)
                        throw new Exception("Discord Bass did not use upstream yawn and nap timing");
                    voiceMotion.Aim(29, true, true, true);
                    if (voiceMotion.Sleep.Target != 0 || voiceMotion.Smile(29.3) <= 0)
                        throw new Exception("Discord Bass did not wake and greet on hover");

                    musicEars.SetValue(null, false);
                    showBass.Invoke(window, [true]);
                    morph.Invoke(window, [voiceCompact]);
                    shapeTargets.Invoke(window, null);
                    preferredMusic.SetValue(null, (int)DiscordMusicState.Mini);
                    shapeTargets.Invoke(window, null);
                    await Task.Delay(450);
                    var sideLayer = (System.Windows.Controls.Canvas)window.FindName("SideMusicBassLayer");
                    if (sideLayer.Children.OfType<BassMascot>().Any(b => b.IsVisible))
                        throw new Exception("Mini cover-only format unexpectedly grew a companion");
                    preferredMusic.SetValue(null, (int)DiscordMusicState.Compact);
                    shapeTargets.Invoke(window, null);
                    discordBass.Invoke(window, [false]);
                    await Task.Delay(450);
                    var musicOnly = (window.FindName("SideMusicBassLayer") as System.Windows.Controls.Canvas)?
                        .Children.OfType<BassMascot>().SingleOrDefault();
                    if (musicOnly is not { IsVisible: true } || callBass.IsVisible)
                        throw new Exception("Disabling Discord Bass also removed the music companion");
                    showBass.Invoke(window, [false]);
                    applyShape.Invoke(window, null);
                    if (musicOnly.IsVisible || window.VoiceChannelName.MaxWidth != 290 || window.BassLayer.Children.Count != 0)
                        throw new Exception("Disabling both Bass switches did not restore the layouts");
                    previewMedia.SetPreviewTrack(null);
                    Console.WriteLine("PASS independent whole-island ears-only modes, no blank slots, and original Discord Bass yawn/hover timing");
                    Console.WriteLine("PASS expanded Discord Bass is larger; both music companion layouts and independent switches work");
                    Console.WriteLine("PASS Discord Bass peeks over both call layouts with avatar tint and a blue fallback for dark avatars");
                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--background-activities"))
                {
                    var viewType = voice.GetType();
                    object Key(string name) => Enum.Parse(viewType, name);
                    var configure = type.GetMethod("ConfigureActivityReader", Hidden)!;
                    var scan = type.GetMethod("ScanActivitiesAsync", Hidden)!;
                    var reader = type.GetField("_activityReader", Hidden)!;
                    var next = type.GetField("_nextActivityScan", Hidden)!;
                    int reads = 0;
                    var sample = new LiveTask("7-Zip", "Synthetic archive", "45%", 45);
                    Func<ActivityService> factory = () => new ActivityService(() =>
                        Interlocked.Increment(ref reads) == 1 ? new[] { sample } : []);
                    if (reader.GetValue(window) != null) throw new Exception("Scanning was enabled at preview startup");

                    morph.Invoke(window, [Key("Idle")]);
                    configure.Invoke(window, [true, factory]);
                    object started = reader.GetValue(window)!;
                    await (Task)scan.Invoke(window, null)!;
                    if (views.Contains(Key("Activities")) || window.LiveValue.Text != "45%" || reads != 1)
                        throw new Exception("Background scanning requires opening the activity page");
                    morph.Invoke(window, [Key("Activity")]);
                    await Task.Delay(350);
                    if (!window.ActivityView.IsVisible || window.LiveName.Text != "7-Zip")
                        throw new Exception("Archive progress is missing from the compact activity card");
                    type.GetMethod("ToggleOpen", Hidden)!.Invoke(window, null);
                    if (type.GetProperty("_panel", Hidden)!.GetValue(window)?.ToString() != "Activities")
                        throw new Exception("Clicking the activity card did not select its details");

                    morph.Invoke(window, [Key("Activities")]);
                    morph.Invoke(window, [Key("Media")]);
                    type.GetMethod("SyncEq", Hidden)!.Invoke(window, null);
                    if (!ReferenceEquals(started, reader.GetValue(window)) ||
                        window.ActivityHit.Visibility != Visibility.Visible || window.Eq.Visibility == Visibility.Visible ||
                        !Equals(window.MediaIndicator.DataContext, sample))
                        throw new Exception("Closing activities stopped scanning or lost the compact music indicator");
                    next.SetValue(window, 0L);
                    await (Task)scan.Invoke(window, null)!;
                    if (reads != 2 || window.ActivityHit.Visibility == Visibility.Visible || window.LiveName.Text.Length != 0)
                        throw new Exception("Finished background operation remained visible");

                    configure.Invoke(window, [false, null]);
                    await (Task)scan.Invoke(window, null)!;
                    if (reads != 2 || reader.GetValue(window) != null)
                        throw new Exception("Disabling activities did not stop scans");
                    Console.WriteLine("PASS background operation data, compact card, click, music indicator, completion and opt-out");
                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--frames"))
                {
                    var small = views.Keys.Cast<object>().Single(k => k.ToString() == "Voice");
                    var idle = views.Keys.Cast<object>().Single(k => k.ToString() == "Idle");
                    var big = views.Keys.Cast<object>().Single(k => k.ToString() == "IdleBig");
                    Console.WriteLine($"Render tier {RenderCapability.Tier >> 16}, glass {Settings.Glass}");
                    var clock = Stopwatch.StartNew();
                    List<double> frames = [];
                    var rectField = type.GetField("_pillRect", Hidden)!;
                    var regionField = type.GetField("_region", Hidden)!;
                    double error = 0, jump = 0, previousHeight = 0;
                    TimeSpan last = TimeSpan.MinValue;
                    void Measure(object? sender, EventArgs args)
                    {
                        var stamp = ((RenderingEventArgs)args).RenderingTime;
                        if (stamp == last) return;
                        last = stamp;
                        frames.Add(clock.Elapsed.TotalMilliseconds);
                        var pill = (Rect)rectField.GetValue(window)!;
                        var regions = ((int L, int T, int R, int B, int Rad)[])regionField.GetValue(window)!;
                        if (pill.IsEmpty || regions.Length == 0) return;
                        var box = window.Island.TransformToAncestor(window).TransformBounds(pill);
                        double dpi = VisualTreeHelper.GetDpi(window).DpiScaleY;
                        error = Math.Max(error, Math.Abs(box.Height - (regions[0].B - regions[0].T) / dpi + 4));
                        if (previousHeight > 0) jump = Math.Max(jump, Math.Abs(previousHeight - box.Height));
                        previousHeight = box.Height;
                    }
                    CompositionTarget.Rendering += Measure;
                    try
                    {
                        foreach (var key in new[] { small, voice, small, voice, idle, big, idle, big, idle, voice })
                        {
                            error = jump = 0;
                            frames.Clear();
                            clock.Restart();
                            morph.Invoke(window, [key]);
                            await Task.Delay(660);
                            var gaps = frames.Zip(frames.Prepend(0d), (now, before) => now - before).Order().ToArray();
                            Console.WriteLine($"{key} {frames.Count} frames in {clock.ElapsedMilliseconds}ms, p95 {gaps[(int)(gaps.Length * .95)]:F1}ms max {gaps.Last():F1}ms regionDiff {error:F1} maxStep {jump:F1} >33ms {gaps.Count(t => t > 33.4)}");
                        }
                    }
                    finally { CompositionTarget.Rendering -= Measure; }
                    finished = true;
                    app.Shutdown();
                    return;
                }
                foreach (var key in Enum.GetValues(voice.GetType()).Cast<object>().Where(k => !k.Equals(voice)).Append(voice))
                {
                    morph.Invoke(window, [key]);
                    await Task.Delay(200);
                    var card = (FrameworkElement)views[key]!;
                    if (!card.IsVisible || card.Opacity <= 0 || card.ActualWidth <= 0 || card.ActualHeight <= 0)
                        throw new Exception($"Invalid layout for {key}: {card.Visibility} opacity {card.Opacity}, {card.RenderSize}");
                    Console.WriteLine($"PASS {key} {card.RenderSize}");
                }
                finished = true;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            app.Shutdown(finished ? 0 : 1);
        }, DispatcherPriority.ApplicationIdle);
        int result = app.Run();
        return finished ? result : 1;
    }
}
