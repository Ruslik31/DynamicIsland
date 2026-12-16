using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland;

static class CompanionProbe
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint command);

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
        Set("_lyrics", false);
        Call("OnMediaChanged");
        object noPanel = Enum.Parse(app.GetNestedType("Panel", BindingFlags.NonPublic)!, "None");
        string View() => app.GetField("_view", hidden)!.GetValue(window)!.ToString()!;
        app.GetField("_forcedView", hidden)!.SetValue(window, null);

        Call("SelectPanel", noPanel);

        Set("_discordBassEarsOnly", true);
        Set("_discordSmallEars", false);
        Set("_musicBassEarsOnly", true);
        Set("_musicSmallEars", false);
        Call("ShowDiscordBass", false);
        Call("ShowIdleBass", false);
        var voiceCat = (BassMascot)app.GetField("_discordBass", hidden)!.GetValue(window)!;
        var smallMusicEars = (BassMascot)app.GetField("_sideMusicBass", hidden)!.GetValue(window)!;
        var lowerMusicEars = (BassMascot)app.GetField("_bottomMusicBass", hidden)!.GetValue(window)!;

        var poseField = typeof(BassMascot).GetField("_pose", hidden)!;
        ((Spring)app.GetField("_userScale", hidden)!.GetValue(window)!).Snap(1.2);
        object voicePanel = Enum.Parse(noPanel.GetType(), "Voice");
        // A one-avatar call can hit the actual minimum. The spring overshoots it when closing.
        var voiceWidthField = app.GetField("_voiceWidth", hidden)!;
        var regularVoiceWidth = voiceWidthField.GetValue(window);
        voiceWidthField.SetValue(window, 64d);
        var bodyWidth = (Spring)app.GetField("_width", hidden)!.GetValue(window)!;
        bool undershot = false;
        Call("UpdateView");
        await Task.Delay(350);
        var overlay = (DiscordEarOverlay)app.GetField("_discordEarOverlay", hidden)!.GetValue(window)!;
        var hoverFlag = app.GetField("_hovered", hidden)!;
        foreach (object panel in new[] { voicePanel, noPanel, voicePanel, noPanel })
        {
            Call("SelectPanel", panel);
            Call("UpdateView");
            for (int frame = 0; frame < 52; frame++)
            {
                await Task.Delay(20);
                if (frame == 4 || frame == 18)
                {
                    hoverFlag.SetValue(window, frame == 18);
                    Call("UpdateTargets");
                }
                if (frame is 14 or 32) Call("StayOnTop");
                if (panel == noPanel && bodyWidth.Value < 63.999) undershot = true;
                if (!voiceCat.IsVisible || !voiceCat.ExternalEars || overlay.DrawingBounds.IsEmpty || !IsWindowVisible(overlay.Handle))
                    throw new Exception($"The Discord ear overlay flickered at frame {frame} while switching to {View()}");
                ViewProbe.CheckEarRegion(window, voiceCat, (BassMascot.Pose)poseField.GetValue(voiceCat)!);
                if (frame % 8 == 3)
                {
                    var rim = new System.Windows.Media.Imaging.RenderTargetBitmap(650, 96, 96, 96, PixelFormats.Pbgra32);
                    rim.Render(overlay.Visual);
                    var rect = overlay.DrawingBounds;
                    int x = (int)Math.Floor(rect.Left), y = Math.Max(0, (int)Math.Floor(rect.Top));
                    int w = (int)Math.Ceiling(rect.Right) - x, h = (int)Math.Ceiling(rect.Bottom) - y;
                    var pixels = new byte[w * h * 4];
                    rim.CopyPixels(new Int32Rect(x, y, w, h), pixels, w * 4, 0);
                    if (!Enumerable.Range(0, w * h).Any(i => i % w < w / 3 && pixels[i * 4 + 3] > 45) ||
                        !Enumerable.Range(0, w * h).Any(i => i % w > 2 * w / 3 && pixels[i * 4 + 3] > 45))
                        throw new Exception($"Missing raster ear on one side at frame {frame}");
                }
            }
        }
        if (!undershot) throw new Exception("Narrow Discord regression did not exercise the closing spring overshoot");
        voiceWidthField.SetValue(window, regularVoiceWidth);
        Call("UpdateTargets");
        hoverFlag.SetValue(window, false);
        var mainHwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (GetWindow(overlay.Handle, 4) != mainHwnd)
            throw new Exception("The decorative popup is not owned by the island");
        var oldClip = ((int L, int T, int R, int B, int Rad)[])app.GetField("_region", hidden)!.GetValue(window)!;
        if (!Native.SetShapeRegion(mainHwnd, [], []))
            throw new Exception("Could not temporarily blank the test owner's region");
        try
        {
            if (!IsWindowVisible(overlay.Handle) || overlay.DrawingBounds.IsEmpty ||
                !Native.IsClickThrough(overlay.Handle))
                throw new Exception("The decorative popup depends on the owner region or receives input");
        }
        finally
        {
            if (!Native.SetShapeRegion(mainHwnd, oldClip, []))
                throw new Exception("Could not restore the test owner's region");
            app.GetField("_region", hidden)!.SetValue(window, Array.Empty<(int, int, int, int, int)>());
            Call("ApplyShape");
        }
        Console.WriteLine("PASS two expand/collapse cycles including a full second after each close, raster checks and independence from the owner clip");

        foreach (var state in new[] { DiscordMusicState.Compact, DiscordMusicState.Normal, DiscordMusicState.Mini })
        {
            Set("_discordMusicState", (int)state);
            morph.Invoke(window, [Key("Voice")]);
            Call("UpdateView");
            await Task.Delay(750);
            var card = state == DiscordMusicState.Normal ? window.BottomMusic : window.Bubble;
            if (!card.IsVisible || card.ReadLocalValue(UIElement.IsHitTestVisibleProperty) is not true)
                throw new Exception($"Missing music companion in {state}: view={View()}, wants={Call("WantsMusicBubble")}, voice={app.GetProperty("ShowsVoice", hidden)!.GetValue(window)}, card={card.Visibility}/{card.IsHitTestVisible}, split={((Spring)app.GetField("_bubbleSplit", hidden)!.GetValue(window)!).Value}");
            if (state == DiscordMusicState.Compact && (!window.BubbleEq.IsVisible || window.BubbleEq.Opacity < .9) ||
                state == DiscordMusicState.Normal && !window.NormalEq.IsVisible)
                throw new Exception($"The {state} companion lost its equalizer in ears-only mode");
            bool lower = state == DiscordMusicState.Normal;
            app.GetField("_dockDragBottom", hidden)!.SetValue(window, lower);
            var slideX = (Spring)app.GetField("_bubbleDrag", hidden)!.GetValue(window)!;
            var slideY = (Spring)app.GetField("_bubbleDragY", hidden)!.GetValue(window)!;
            Rect Bounds() => card.TransformToAncestor(window).TransformBounds(new Rect(card.RenderSize));
            var parked = Bounds();
            foreach (double x in new[] { -1200d, 1200d })
            {
                slideX.Snap(x);
                Call("ApplyShape");
                var sliding = Bounds();
                if (Math.Abs(sliding.Top - parked.Top) > 1 || sliding.Left < -1 || sliding.Right > window.ActualWidth + 1)
                    throw new Exception($"Horizontal dock left its rail or window: {state}, parked={parked}, moving={sliding}");
            }
            slideX.Snap(0);
            slideY.Snap(1200);
            Call("ApplyShape");
            var draggedDown = Bounds();
            if (Math.Abs(draggedDown.Left - parked.Left) > 1 || draggedDown.Bottom > window.ActualHeight + 1)
                throw new Exception($"Vertical dock left its rail or window: {state}, parked={parked}, moving={draggedDown}");
            slideY.Snap(0);
            Call("ApplyShape");
            Point point = card.TranslatePoint(new Point(card.ActualWidth * .72, 17), window);
            var isBottom = state == DiscordMusicState.Normal;
            var hover = (Spring)app.GetField(isBottom ? "_bottomMusicScale" : "_bubbleScale", hidden)!.GetValue(window)!;
            for (int click = 0; click < 2; click++)
            {
                Call("SyncCompanionPointerAt", point);
                await Task.Delay(170);
                if (hover.Target < 1.05 || !(bool)Call("TryOpenMusicCompanionAt", point)! || View() != "MediaBig")
                    throw new Exception($"Click {click}: stationary point {point} did not highlight and reopen music in {state}; hover={hover.Target}, view={View()}");
                if (isBottom)
                {
                    await Task.Delay(45);
                    if (window.BottomMusic.ReadLocalValue(UIElement.IsHitTestVisibleProperty) is true)
                        throw new Exception("The outgoing music surface intercepted input during expansion");
                }
                await Task.Delay(530);
                Call("SelectPanel", noPanel);
                Call("UpdateView");
                if (click == 0)
                {
                    await Task.Delay(90);
                    if (!(bool)Call("TryOpenMusicCompanionAt", point)! || View() != "MediaBig")
                        throw new Exception($"Quick click while closing did not return to music in {state}: {View()}");
                    await Task.Delay(380);
                    Call("SelectPanel", noPanel);
                    Call("UpdateView");
                }
                bool sawDualEars = false, sawVoiceDuringReturn = false, sawMusicDuringReturn = false;
                for (int frame = 0; frame < 40; frame++)
                {
                    await Task.Delay(20);
                    bool voiceVisible = View() == "Voice" && window.VoiceView.IsVisible && window.VoiceView.Opacity > .2 ||
                        window.ReturnVoiceLayer.IsVisible && window.ReturnVoiceLayer.Opacity > .2;
                    bool musicVisible = state == DiscordMusicState.Compact && window.Bubble.IsVisible &&
                            window.BubbleBody.Opacity * window.BubbleMusic.Opacity > .2 ||
                        state == DiscordMusicState.Normal && window.BottomMusic.IsVisible && window.BottomMusic.Opacity > .2;
                    if (voiceVisible && (!voiceCat.IsVisible || voiceCat.DrawingBounds().IsEmpty))
                        throw new Exception($"Voice ears dropped while its island was drawn, {state} frame {frame}: voice={window.VoiceView.Opacity:F2}, mascot={voiceCat.IsVisible}/{voiceCat.Opacity:F2}, ink={voiceCat.DrawingBounds()}");
                    var musicEars = isBottom ? lowerMusicEars : smallMusicEars;
                    if (musicVisible && (!musicEars.IsVisible || musicEars.DrawingBounds().IsEmpty))
                        throw new Exception($"Music ears dropped while its island was drawn, {state} frame {frame}");
                    sawDualEars |= voiceVisible && musicVisible;
                    sawVoiceDuringReturn |= voiceVisible && window.ReturnVoiceLayer.IsVisible;
                    sawMusicDuringReturn |= musicVisible && (View() == "MediaBig" || frame < 5);
                }
                if (state != DiscordMusicState.Mini && (!sawDualEars || !sawMusicDuringReturn) ||
                    state == DiscordMusicState.Normal && !sawVoiceDuringReturn)
                    throw new Exception($"Did not exercise both pairs before the animation settled: {state}");
                if (View() != "Voice") throw new Exception($"Music did not return to Discord in {state}");
            }
            Console.WriteLine($"PASS {state}: fast repeat click during close, stationary pointer after close, and continuous ears on visible islands");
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
        if (Math.Abs(small - 6.25) > .05 || Math.Abs(big - 8.2) > .05 || cat.IsHitTestVisible)
            throw new Exception($"Discord ear choices inverted or clipped: {small} vs {big}");
        Console.WriteLine($"PASS Discord size choices at the default gap: {small:F1} vs {big:F1}");

        Set("_lyrics", false);
        Set("_discordMusicState", (int)DiscordMusicState.Compact);
        var playing = typeof(MediaService).GetProperty(nameof(MediaService.IsPlaying))!;
        playing.SetValue(media, false);
        Call("OnMediaChanged");
        await Task.Delay(750);
        var pauseSide = (BassMascot.Pose)poseField.GetValue(smallMusicEars)!;
        if (!smallMusicEars.IsVisible || !pauseSide.PausedMusic || pauseSide.EarsOnly || pauseSide.FaceX <= 30 ||
            !window.BubbleMusicInfo.IsVisible || window.BubbleMusicArtist.IsVisible || window.BubbleEq.IsVisible ||
            !window.BubbleMusicTitle.Text.Contains("Stationary pointer test"))
            throw new Exception($"Compact pause: Bass={smallMusicEars.IsVisible}/{pauseSide.PausedMusic}/{pauseSide.EarsOnly}/{pauseSide.FaceX:F1}, title={window.BubbleMusicInfo.IsVisible}/{window.BubbleMusicTitle.Text}, artist={window.BubbleMusicArtist.IsVisible}, eq={window.BubbleEq.IsVisible}");
        Set("_discordMusicState", (int)DiscordMusicState.Normal);
        Call("UpdateTargets");
        Call("UpdateLyric", true);
        await Task.Delay(700);
        Call("UpdateLyric", true);
        if (!lowerMusicEars.IsVisible || ((BassMascot.Pose)poseField.GetValue(lowerMusicEars)!) is not { PausedMusic: true, EarsOnly: false } ||
            !window.NormalMusicInfo.IsVisible || window.NormalMusicArtist.IsVisible)
            throw new Exception("Lower music pause did not show the title and quiet Bass");

        Set("_discordEnabled", false);
        Call("UpdateView");
        await Task.Delay(600);
        var solo = (BassMascot)app.GetField("_musicBass", hidden)!.GetValue(window)!;
        var pauseSolo = (BassMascot.Pose)poseField.GetValue(solo)!;
        if (View() != "Media" || !solo.IsVisible || !pauseSolo.PausedMusic || pauseSolo.EarsOnly || pauseSolo.FaceX <= 30)
            throw new Exception("Solo compact player did not use the pause pose");
        if (Environment.GetCommandLineArgs().Contains("--pause-image"))
        {
            Call("ApplyShape");
            window.UpdateLayout();
            int w = (int)Math.Ceiling(window.ActualWidth), h = (int)Math.Ceiling(window.ActualHeight);
            var shot = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            shot.Render(window);
            Rect pill = window.Island.TransformToAncestor(window).TransformBounds(pauseSolo.Pill);
            var crop = new System.Windows.Media.Imaging.CroppedBitmap(shot, new Int32Rect(
                Math.Max(0, (int)pill.Left - 8), 0, (int)pill.Width + 16, (int)pill.Bottom + 8));
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(crop));
            using var png = System.IO.File.Create(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "island-paused22.png"));
            encoder.Save(png);
        }
        playing.SetValue(media, true);
        Call("OnMediaChanged");
        await Task.Delay(500);
        var playSolo = (BassMascot.Pose)poseField.GetValue(solo)!;
        if (!playSolo.EarsOnly || playSolo.PausedMusic || !window.Eq.IsVisible || !Settings.MusicBassEarsOnly)
            throw new Exception("Resume did not restore ears-only and the equalizer");
        Console.WriteLine("PASS paused title and quiet Bass in side, lower and solo music; resume restores ears-only and EQ");

        morph.Invoke(window, [Key("Look")]);
        await Task.Delay(350);
        var views = (System.Collections.IDictionary)app.GetField("_views", hidden)!.GetValue(window)!;
        var look = (FrameworkElement)views[Key("Look")]!;
        if (look.FindName("CompactMusicAnimationSwitch") is not Toggle ||
            look.FindName("CompactBackdropStrip") != null || window.CompactGlow is not Aura)
            throw new Exception("The old compact wave switch or its renderer was not restored");
        Console.WriteLine("PASS the original compact wave switch and Aura renderer are restored");

        Set("_discordEnabled", true);
        Set("_discordMusicState", (int)DiscordMusicState.Normal);
        Set("_bass", true);
        Set("_discordBass", true);
        Set("_musicBassEarsOnly", true);
        Set("_discordBassEarsOnly", true);
        Set("_musicSmallEars", false);
        Set("_discordSmallEars", true);
        Call("ShowDiscordBass", true);
        Call("ShowIdleBass", true);
        Call("UpdateView");
        await Task.Delay(750);
        var combinedDiscord = (BassMascot.Pose)poseField.GetValue(voiceCat)!;
        var combinedMusic = (BassMascot.Pose)poseField.GetValue(lowerMusicEars)!;
        if (combinedDiscord.EarsOnly || combinedDiscord.FaceX <= 18 || !window.VoiceBassSlot.IsVisible ||
            combinedMusic.EarsOnly || combinedMusic.Pill.Width < 180 || combinedMusic.FaceX <= 30)
            throw new Exception($"Combined cat and outer ears failed: Discord={combinedDiscord}, music={combinedMusic}");
        Set("_discordBassEarsOnly", false);
        Set("_musicBassEarsOnly", false);
        Call("ShowDiscordBass", true);
        Call("ShowIdleBass", true);
        Call("ApplyShape");
        if (((BassMascot.Pose)poseField.GetValue(voiceCat)!).FaceX != 0 ||
            ((BassMascot.Pose)poseField.GetValue(lowerMusicEars)!).Pill.Width > 80)
            throw new Exception("Turning off extra ears did not leave the original cat with its own ears");
        Set("_bass", false);
        Set("_discordBass", false);
        Call("ShowDiscordBass", false);
        Call("ShowIdleBass", false);
        if (app.GetField("_musicBass", hidden)!.GetValue(window) != null ||
            app.GetField("_discordBass", hidden)!.GetValue(window) != null)
            throw new Exception("Both toggles off retained a mascot");
        Console.WriteLine("PASS real WPF rendering: combined rim ears plus cat, cat alone, ears alone and both off");

        Set("_trackSwipe", true);
        var grab = app.GetField("_grab", hidden)!;
        bool MainDragUses(string expected)
        {
            Call("BeginHorizontalGrab");
            bool correct = grab.GetValue(window)!.ToString() == expected;
            grab.SetValue(window, Enum.Parse(grab.FieldType, "None"));
            return correct;
        }
        if (View() != "Voice" || !MainDragUses("Move"))
            throw new Exception("Music playback with track swipes enabled blocked moving the main Discord island");
        Set("_discordEnabled", false);
        Call("UpdateView");
        if (View() != "Media" || !MainDragUses("TrackLean"))
            throw new Exception("The standalone main music island lost its opt-in track swipe");
        Set("_discordEnabled", true);
        Call("UpdateView");
        Console.WriteLine("PASS main Discord always moves during music; solo music still honors its track-swipe switch");

        var skip = app.GetField("_skipDirection", hidden)!;
        foreach (bool leftNext in new[] { false, true })
        {
            Set("_trackSwipeLeftNext", leftNext);
            int nextForLeft = leftNext ? 1 : -1;
            if (!(bool)Call("SkipBySwipe", -55d, 0d)! || (int)skip.GetValue(window)! != nextForLeft ||
                !(bool)Call("SkipBySwipe", 55d, 0d)! || (int)skip.GetValue(window)! != -nextForLeft)
                throw new Exception("Horizontal swipes did not honor the selected direction");
        }
        morph.Invoke(window, [Key("Menu")]);
        await Task.Delay(350);
        if (!window.MenuSwipeLeftSegments.IsVisible || window.MenuSwipeLeftSegments.Labels != "Назад|Далее" ||
            window.MenuSwipeLeftSegments.Parent == window.MenuTrackSwipeSwitch.Parent)
            throw new Exception("Gesture direction selector is missing or not independent of the main switch");
        Console.WriteLine("PASS both swipe directions and independent menu selector");

    }
}
