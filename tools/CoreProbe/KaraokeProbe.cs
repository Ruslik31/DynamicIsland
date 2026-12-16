using System.Collections;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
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