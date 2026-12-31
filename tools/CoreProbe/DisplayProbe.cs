using System.Collections;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland;

static class DisplayProbe
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    public static async Task Run(MainWindow window, IDictionary views, Type viewType)
    {
        var type = typeof(MainWindow);
        FieldInfo Field(string name) => type.GetField(name, Hidden)!;
        object? Call(string name, params object?[] values) => type.GetMethod(name, Hidden)!.Invoke(window, values);
        void Set(string name, object value) => typeof(Settings).GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, value);
        var panelType = type.GetNestedType("Panel", BindingFlags.NonPublic)!;
        var hwnd = new WindowInteropHelper(window).Handle;
        var failures = new List<string>();
        void Check(bool success, string name)
        {
            Console.WriteLine((success ? "PASS " : "FAIL ") + name);
            if (!success) failures.Add(name);
        }
        void Panel(string name)
        {
            Call("SelectPanel", Enum.Parse(panelType, name));
            Call("UpdateView");
            Call("UpdateTargets");
        }
        void Settle()
        {
            window.UpdateLayout();
            for (int i = 0; i < 80; ++i) Call("AdvanceShape", .025);
            window.UpdateLayout();
            Call("ApplyShape");
        }
        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
        bool InRegion(Point point)
        {
            var p = window.PointToScreen(point);
            return !Native.OutsideShape(hwnd, (int)p.X, (int)p.Y);
        }

        foreach (var name in new[] { "_discordEnabled", "_discordVoice", "_discordMusicBubble", "_music" }) Set(name, true);
        Set("_mode", IslandMode.Economy);
        Set("_lyrics", false);
        Set("_autoHide", true);
        Field("_forcedView").SetValue(window, null);
        Field("_moveX").GetValue(window).AsSpring().Snap(0);
        Field("_userScale").GetValue(window).AsSpring().Snap(1.2);
        Field("_topGap").GetValue(window).AsSpring().Snap(8);
        var media = (MediaService)Field("_media").GetValue(window)!;
        media.SetPreviewTrack("Display probe");
        typeof(MediaService).GetProperty(nameof(MediaService.IsPlaying))!.SetValue(media, true);
        Field("_lastPlayedAt").SetValue(window, DateTime.UtcNow);
        Call("OnMediaChanged");
        Panel("None");
        var shelf = (Shelf)Field("_shelf").GetValue(window)!;
        var items = (List<Shelf.Item>)typeof(Shelf).GetField("_items", Hidden)!.GetValue(shelf)!;
        items.Clear();
        items.Add(new Shelf.Item("fixture.txt"));
        Call("SyncShelf");
        var timer = (Countdown)Field("_countdown").GetValue(window)!;
        timer.Start(TimeSpan.FromMinutes(5));

        foreach (var mode in new[] { DiscordMusicState.Normal, DiscordMusicState.Compact, DiscordMusicState.Mini })
        {
            Set("_discordMusicState", (int)mode);
            Panel("None");
            Settle();
            var card = mode == DiscordMusicState.Normal ? window.BottomMusic : window.Bubble;
            Check(window.ActualHeight <= 185 && Bounds(card).Bottom + 2 <= window.ActualHeight,
                $"{mode} companion fits compact native surface");
            foreach (var flag in new[] { "_sentAway", "_hiddenByFullscreen", "_atEdge" })
            {
                var previous = card.TranslatePoint(new Point(card.ActualWidth / 2, 17), window);
                Check(card.IsVisible && InRegion(previous) && window.Bubble.IsVisible, $"{mode} visible before {flag}");
                if (flag == "_atEdge") Call("HideAtEdge");
                else Field(flag).SetValue(window, true);
                Call("UpdateTargets");
                Settle();
                bool edge = flag == "_atEdge";
                var middle = window.ActualWidth / 2;
                var bitmap = new RenderTargetBitmap((int)window.ActualWidth, 100, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(window);
                var pixels = new byte[bitmap.PixelWidth * 100 * 4];
                bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
                bool ink = false;
                for (int y = edge ? 20 : 0; y < 100; ++y)
                    for (int x = 0; x < bitmap.PixelWidth; ++x)
                        ink |= pixels[4 * (y * bitmap.PixelWidth + x) + 3] > 4;
                Check(!ink && Bounds(card).Bottom < 0 && Bounds(window.Bubble).Bottom < 0 &&
                      !InRegion(previous) && !InRegion(new Point(middle, 30)) &&
                      InRegion(new Point(middle, 7)) == edge && window.EdgeZone.IsVisible == edge,
                      $"{mode} {flag} hides all content and leaves only the requested return zone");
                Field(flag).SetValue(window, false);
                Call("UpdateTargets");
                Settle();
                Check(InRegion(previous) && !window.EdgeZone.IsVisible, $"{mode} restores after {flag}");
            }
            Call("OpenCompanionPlayer", mode == DiscordMusicState.Normal);
            Settle();
            Check(window.MediaBigView.IsVisible && window.Pill.Height >= 120 && window.Pill.Width >= 375 &&
                window.ActualHeight > 600, $"{mode} opens the full player without another pointer event");
            Panel("None");
            Settle();
        }
        timer.Stop();
        items.Clear();
        Call("SyncShelf");
        Set("_discordMusicState", (int)DiscordMusicState.Normal);
        Panel("None");
        Settle();
        foreach (var flag in new[] { "_bottomMusicHovered", "_bottomMusicPressed", "_bubblePressed", "_musicDockPressed" })
        {
            Field(flag).SetValue(window, true);
            Call("HideAtEdge");
            Check(!(bool)Field("_atEdge").GetValue(window)!, $"hold off auto-hide during {flag}");
            Field(flag).SetValue(window, false);
        }
        Call("HideAtEdge");
        Check((bool)Field("_atEdge").GetValue(window)!, "edge hide re-arms after interaction");
        Set("_discordMusicBubble", false);
        Call("UpdateTargets");
        Settle();
        Check(window.ActualHeight <= 100, "edge handle rests in a compact window when music is separate");
        var pull = Field("_edgePull").GetValue(window).AsSpring();
        pull.Snap(112); // Large but valid resisted pull, below the 124 DIP limit.
        Settle();
        var handle = Bounds(window.EdgeZone);
        Check(window.EdgeZone.IsVisible && handle.Top > 96 && handle.Bottom <= window.ActualHeight &&
            InRegion(new Point(handle.Left + handle.Width / 2, handle.Top + 7)),
            "long edge pull stays inside the window and hit region while held");
        pull.Target = 0;
        Call("AdvanceShape", .01);
        window.UpdateLayout();
        Check(Bounds(window.EdgeZone).Bottom <= window.ActualHeight, "returning edge handle has room to spring back");
        Settle();
        Check(window.ActualHeight <= 100, "edge handle releases extra height after settling");
        Set("_discordMusicBubble", true);
        Field("_atEdge").SetValue(window, false);

        var lyrics = (LyricsService)Field("_lyrics").GetValue(window)!;
        var candidate = typeof(LyricsService).GetNestedType("Candidate", BindingFlags.NonPublic)!;
        var source = Array.CreateInstance(candidate, 1);
        source.SetValue(Activator.CreateInstance(candidate, 60d, 14d, new LyricsService.Line[]
            { new(TimeSpan.Zero, "A"), new(TimeSpan.FromSeconds(14), "B") }), 0);
        var found = Array.CreateInstance(candidate.MakeArrayType(), 1);
        found.SetValue(source, 0);
        typeof(LyricsService).GetField("_found", Hidden)!.SetValue(lyrics, found);
        typeof(MediaService).GetField("_duration", Hidden)!.SetValue(media, TimeSpan.FromSeconds(60));
        foreach (var mode in new[] { DiscordMusicState.Normal, DiscordMusicState.Compact })
        {
            Set("_discordMusicState", (int)mode);
            Panel("None");
            Settle();
            Panel("Player");
            Settle();
            Check(window.PlayerLyricLines.Children.Count == 2, $"{mode} builds both lyric rows");
            Panel("None");
            Panel("Player");
            Settle();
            await Task.Delay(250);
            Check(window.PlayerLyricLines.Children.Count == 2, $"{mode} rapid reopen keeps visible lyrics");
            Panel("None");
            Settle();
            await Task.Delay(300);
            Check(!window.MediaBigView.IsVisible && window.PlayerLyricLines.Children.Count == 0,
                  $"{mode} final close releases hidden lyrics");
        }

        Set("_discordMusicState", (int)DiscordMusicState.Normal);
        // Simulate staying inside the open page while switching displays. Preview does not take pointer input.
        Field("_hovered").SetValue(window, true);
        var display = (Native.Display)Field("_display").GetValue(window)!;
        foreach (var (pixels, dpi, zoom) in new[] { (720, 1.5, 1.2), (768, 1.5, 1.3), (1080, 1d, 1d) })
        {
            var real = Native.WindowBounds(hwnd);
            var bounds = new Int32Rect((int)real.Left, (int)real.Top, (int)Math.Round(window.Width * dpi), pixels);
            Field("_display").SetValue(window, new Native.Display(display.Handle, "probe", bounds, true, dpi));
            Field("_userScale").GetValue(window).AsSpring().Snap(zoom);
            foreach (var name in new[] { "Menu", "Settings", "Look" })
            {
                Panel(name);
                Settle();
                await Task.Delay(840);
                var grid = (Grid)views[Enum.Parse(viewType, name)]!;
                Check(grid.IsVisible && Bounds(grid).Bottom * dpi <= pixels + 1, $"{name} fits {pixels}px at {dpi * 100}% × {zoom * 100}%");
                Check(window.BottomMusic.IsVisible && Bounds(window.BottomMusic).Top >= Bounds(grid).Bottom - 1 &&
                      Bounds(window.BottomMusic).Bottom * dpi <= pixels + 1,
                      $"lower dock clears {name} at {pixels}px");
                if (name == "Look")
                {
                    var size = (Button)grid.FindName("SizeRow");
                    Check(Bounds(size).Top >= 0 && Bounds(size).Bottom * dpi <= pixels, "island size can be changed");
                    continue;
                }
                var scroll = grid.Children[0] as ScrollViewer;
                var rows = (RowList)(scroll?.Content ?? grid.Children[0]);
                if (scroll != null)
                {
                    for (int i = 0; i < 4; ++i)
                    {
                        if (!(bool)Call("ScrollPage", 1)!) throw new Exception("Wheel would change the volume");
                        window.UpdateLayout();
                        await Task.Delay(25);
                    }
                }
                foreach (var button in rows.Children.OfType<Button>().TakeLast(name == "Menu" ? 2 : 1))
                {
                    var pos = Bounds(button);
                    var point = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), window);
                    Check(pos.Bottom * dpi <= pixels + 1 && pos.Top >= 0 && InRegion(point),
                        $"{name} lower action reachable at {pixels}px");
                }
            }
        }
        if (failures.Count > 0) throw new Exception($"{failures.Count} display regressions: {string.Join(", ", failures)}");
    }

    static Spring AsSpring(this object? value) => (Spring)value!;
}
