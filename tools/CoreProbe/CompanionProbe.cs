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

        Set("_discordBassEarsOnly", true);
        Set("_discordSmallEars", false);
        Set("_musicBassEarsOnly", true);
        Set("_musicSmallEars", false);
        Call("ShowDiscordBass", false);
        Call("ShowIdleBass", false);
        var voiceCat = (BassMascot)app.GetField("_discordBass", hidden)!.GetValue(window)!;
        var smallMusicEars = (BassMascot)app.GetField("_sideMusicBass", hidden)!.GetValue(window)!;
        var lowerMusicEars = (BassMascot)app.GetField("_bottomMusicBass", hidden)!.GetValue(window)!;

        object voicePanel = Enum.Parse(noPanel.GetType(), "Voice");
        Call("UpdateView");
        await Task.Delay(350);
        foreach (object panel in new[] { voicePanel, noPanel })
        {
            Call("SelectPanel", panel);
            Call("UpdateView");
            for (int frame = 0; frame < 19; frame++)
            {
                await Task.Delay(19);
                if (!voiceCat.IsVisible || voiceCat.DrawingBounds().IsEmpty)
                    throw new Exception($"Discord ears flickered at frame {frame} when switching to {View()}");
            }
        }
        Console.WriteLine("PASS Discord ears remain rendered throughout expand and collapse");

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

        morph.Invoke(window, [Key("Look")]);
        await Task.Delay(350);
        var views = (System.Collections.IDictionary)app.GetField("_views", hidden)!.GetValue(window)!;
        var look = (FrameworkElement)views[Key("Look")]!;
        if (look.FindName("CompactMusicAnimationSwitch") is not Toggle ||
            look.FindName("CompactBackdropStrip") != null || window.CompactGlow is not Aura)
            throw new Exception("The old compact wave switch or its renderer was not restored");
        Console.WriteLine("PASS the original compact wave switch and Aura renderer are restored");

    }
}
