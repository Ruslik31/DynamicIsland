using System.Collections;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland;

static class KaraokeProbe
{
    internal static async Task Run(MainWindow window, IDictionary views, MethodInfo morph, Type viewType)
    {
        object Key(string name) => Enum.Parse(viewType, name);
        var key = Key("Karaoke");
        if (views.Contains(key)) throw new Exception("Karaoke instantiated on startup");
        morph.Invoke(window, [key]);
        await Task.Delay(350);
        if (views[key] is not KaraokeView page || !page.IsVisible || page.ActualHeight <= 0)
            throw new Exception("Karaoke panel did not open");

        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags settings = BindingFlags.Static | BindingFlags.NonPublic;
        var rimSetting = typeof(Settings).GetField("_rim", settings)!;
        var accent = typeof(Settings).GetField("_accent", settings)!;
        rimSetting.SetValue(null, true);
        accent.SetValue(null, 0);
        var media = (MediaService)typeof(MainWindow).GetField("_media", hidden)!.GetValue(window)!;
        media.SetPreviewTrack("Synthetic");
        typeof(MainWindow).GetField("_cover", hidden)!.SetValue(window, new DrawingImage());
        var palette = typeof(MediaService).GetProperty(nameof(MediaService.Palette))!;
        var syncRim = typeof(MainWindow).GetMethod("SyncRim", hidden)!;
        var rim = (SolidColorBrush)typeof(Goo).GetField("_rim", hidden)!.GetValue(window.Body)!;
        foreach (var color in new[] { Colors.Coral, Colors.DeepSkyBlue })
        {
            palette.SetValue(media, new[] { color });
            syncRim.Invoke(window, null);
            await Task.Delay(530);
            if (rim.Color.R != color.R || rim.Color.G != color.G || rim.Color.B != color.B || rim.Color.A <= 32)
                throw new Exception($"Karaoke rim {rim.Color} did not follow the track palette {color}");
        }
        rimSetting.SetValue(null, false);
        syncRim.Invoke(window, null);
        await Task.Delay(530);
        if (rim.Color is not { A: 32, R: 255, G: 255, B: 255 })
            throw new Exception($"Disabled karaoke rim was not neutral: {rim.Color}");
        Console.WriteLine("PASS karaoke rim follows the track palette and the rim setting");

        LyricsService.Line[] track = [new(TimeSpan.Zero, "A long synthetic line with words that must wrap across the full width of karaoke and may take additional rows."),
            new(TimeSpan.FromSeconds(4), "Second line")];
        page.Update("Synthetic", true, false, TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(2), 0, track);
        if (page.Rows.Children.Count != 2 || ((Button)page.Rows.Children[0]).Content is not Lyric first || first.Progress != .5)
            throw new Exception("Karaoke did not construct rows and fill the active line");
        TimeSpan? actual = null;
        page.Seek += value => actual = value;
        ((Button)page.Rows.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (actual != track[1].Time) throw new Exception("Karaoke row did not seek to its timestamp");
        actual = null;
        page.Update("Synthetic", false, false, TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(2), 0, track);
        ((Button)page.Rows.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (actual != null) throw new Exception("Unseekable karaoke row requested seek");
        page.Update("Next track", false, true, TimeSpan.Zero, TimeSpan.Zero, -1, []);
        if (page.Rows.Children.Count != 0 || !page.Empty.IsVisible)
            throw new Exception("Changing tracks retained stale karaoke rows");
        page.Update("Synthetic", true, false, TimeSpan.FromSeconds(8), TimeSpan.Zero, 0, track);
        morph.Invoke(window, [Key("MediaBig")]);
        await Task.Delay(450);
        if (page.Rows.Children.Count != 0 || page.IsVisible) throw new Exception("Leaving karaoke did not release rows");
        Console.WriteLine("PASS karaoke lazily opens, follows timed text, seeks only when enabled and drops stale or hidden rows");
    }
}