using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland;

static class CompanionProbe
{
    internal static async Task Run(MainWindow window, MethodInfo morph, Type viewType)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags settings = BindingFlags.Static | BindingFlags.NonPublic;
        var app = typeof(MainWindow);
        object Key(string name) => Enum.Parse(viewType, name);
        object? Call(string name, params object?[] values) => app.GetMethod(name, hidden)!.Invoke(window, values);
        void Set(string name, object value) => typeof(Settings).GetField(name, settings)!.SetValue(null, value);
        foreach (var flag in new[] { "_discordEnabled", "_discordVoice", "_discordMusicBubble", "_music" }) Set(flag, true);
        Set("_mode", IslandMode.Normal);
        var media = (MediaService)app.GetField("_media", hidden)!.GetValue(window)!;
        media.SetPreviewTrack("Stationary pointer test");
        typeof(MediaService).GetProperty(nameof(MediaService.IsPlaying))!.SetValue(media, true);
        app.GetField("_lastPlayedAt", hidden)!.SetValue(window, DateTime.UtcNow);
        object noPanel = Enum.Parse(app.GetNestedType("Panel", BindingFlags.NonPublic)!, "None");
        string View() => app.GetField("_view", hidden)!.GetValue(window)!.ToString()!;
        app.GetField("_forcedView", hidden)!.SetValue(window, null);

        Call("SelectPanel", noPanel);

        foreach (var state in new[] { DiscordMusicState.Compact, DiscordMusicState.Normal, DiscordMusicState.Mini })
        {
            Set("_discordMusicState", (int)state);
            morph.Invoke(window, [Key("Voice")]);
            Call("UpdateView");
            await Task.Delay(750);
            var card = state == DiscordMusicState.Normal ? window.BottomMusic : window.Bubble;
            if (!card.IsVisible || card.ReadLocalValue(UIElement.IsHitTestVisibleProperty) is not true)
                throw new Exception($"Missing music companion in {state}: view={View()}, wants={Call("WantsMusicBubble")}, voice={app.GetProperty("ShowsVoice", hidden)!.GetValue(window)}, card={card.Visibility}/{card.IsHitTestVisible}, split={((Spring)app.GetField("_bubbleSplit", hidden)!.GetValue(window)!).Value}");
            Point point = card.TranslatePoint(new Point(card.ActualWidth * .72, 17), window);
            var isBottom = state == DiscordMusicState.Normal;
            var hover = (Spring)app.GetField(isBottom ? "_bottomMusicScale" : "_bubbleScale", hidden)!.GetValue(window)!;
            for (int click = 0; click < 2; click++)
            {
                Call("SyncCompanionPointerAt", point);
                await Task.Delay(170);
                if (hover.Target < 1.05 || !(bool)Call("TryOpenMusicCompanionAt", point)! || View() != "MediaBig")
                    throw new Exception($"Click {click}: stationary point {point} did not highlight and reopen music in {state}; hover={hover.Target}, view={View()}");
                await Task.Delay(530);
                Call("SelectPanel", noPanel);
                Call("UpdateView");
                await Task.Delay(1000);
                if (View() != "Voice") throw new Exception($"Music did not return to Discord in {state}");
            }
            Console.WriteLine($"PASS {state}: same window-relative point highlights and reopens music twice");
        }

        Set("_discordBassEarsOnly", true);
        var gap = (Spring)app.GetField("_topGap", hidden)!.GetValue(window)!;
        gap.Snap(8);
        Call("ShowDiscordBass", false);
        Call("ApplyShape");
        var cat = (BassMascot)app.GetField("_discordBass", hidden)!.GetValue(window)!;
        var pose = typeof(BassMascot).GetField("_pose", hidden)!;
        Set("_discordSmallEars", true);
        Call("ApplyShape");
        double small = ((BassMascot.Pose)pose.GetValue(cat)!).Gap;
        Set("_discordSmallEars", false);
        Call("ApplyShape");
        double big = ((BassMascot.Pose)pose.GetValue(cat)!).Gap;
        if (small is < 7 or > 9 || big < 19 || cat.IsHitTestVisible)
            throw new Exception($"Discord ear choices inverted or clipped: {small} vs {big}");
        Console.WriteLine($"PASS Discord size choices at the default gap: {small:F1} vs {big:F1}");

        void CheckLayer(CompactBackdropLayer layer, params Type[] expected)
        {
            if (!layer.Children.Cast<UIElement>().Select(x => x.GetType()).SequenceEqual(expected) ||
                layer.IsHitTestVisible || !layer.ClipToBounds)
                throw new Exception($"Compact background layers are wrong for choice {Settings.CompactBackdropChoice}");
        }

        var swatch = new DrawingImage(new GeometryDrawing(Brushes.Coral, null, new RectangleGeometry(new Rect(0, 0, 64, 64))));
        app.GetField("_cover", hidden)!.SetValue(window, swatch);
        var layers = new[] { window.CompactGlow, window.BubbleGlow, window.BottomMusicGlow };
        foreach (var layer in layers) layer.SetArt(swatch, false);
        Type[][] visuals = [[], [typeof(Aura)], [typeof(DotMatrix)], [typeof(StarField)],
            [typeof(StarField), typeof(DotMatrix)], [typeof(CoverBackdrop)]];
        var fullBackdrop = Settings.Backdrop;
        var pixelsSeen = new HashSet<string>();
        var levels = new SpectrumLevels();
        for (int choice = 0; choice < visuals.Length; choice++)
        {
            Set("_compactBackdropChoice", choice);
            Call("SyncCompactAnimation");
            foreach (var layer in layers) CheckLayer(layer, visuals[choice]);
            if (Settings.Backdrop != fullBackdrop) throw new Exception("Compact effect changed the full player");
            if (choice == 0) continue;
            window.UpdateLayout();
            var active = window.CompactGlow;
            levels.Follow(Enumerable.Repeat(.72f, SpectrumAnalyzer.Bands).ToArray(), window.Eq, playing: true, dt: .2);
            active.Tick(window.Eq, levels, true, 1, .2);
            int w = (int)Math.Ceiling(active.ActualWidth), h = (int)Math.Ceiling(active.ActualHeight);
            var image = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            await Task.Delay(90);
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
                context.DrawRectangle(new VisualBrush(active) { Stretch = Stretch.Fill }, null, new Rect(0, 0, w, h));
            image.Render(visual);
            byte[] pixels = new byte[w * h * 4];
            image.CopyPixels(pixels, w * 4, 0);
            string fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels));
            if (!pixels.Where((value, i) => i % 4 == 3 && value >= 8).Any() || !pixelsSeen.Add(fingerprint))
                throw new Exception($"Choice {choice} did not draw a distinct compact background ({active.IsVisible}, {w}x{h}, alpha={pixels.Where((_, i) => i % 4 == 3).Max()})");
        }
        Set("_discordMusicState", (int)DiscordMusicState.Normal);
        Call("UpdateView");
        Call("UpdateTargets");
        await Task.Delay(650);
        if (!window.CompactGlow.IsVisible || window.BubbleGlow.IsVisible || !window.BottomMusicGlow.IsVisible)
            throw new Exception("Compact effects render in the wrong places in the lower layout");
        Set("_discordMusicState", (int)DiscordMusicState.Compact);
        Call("UpdateTargets");
        await Task.Delay(650);
        if (!window.CompactGlow.IsVisible || !window.BubbleGlow.IsVisible || window.BottomMusicGlow.IsVisible)
            throw new Exception("Compact effects render in the wrong places in the side layout");
        Set("_compactBackdropChoice", 0);
        Call("SyncCompactAnimation");
        if (layers.Any(x => x.IsVisible || x.Children.Count != 0)) throw new Exception("Off retained a compact effect");
        Console.WriteLine("PASS all five compact backgrounds plus Off; independent of the full player, clipped, click-through and routed to the correct islands");
    }
}
