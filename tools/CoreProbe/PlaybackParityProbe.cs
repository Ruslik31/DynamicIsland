using System.Reflection;
using System.Windows;
using System.Windows.Media;
using DynamicIsland;

static class PlaybackParityProbe
{
    internal static async Task Run(MainWindow window, Type viewType)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags settings = BindingFlags.Static | BindingFlags.NonPublic;
        var app = typeof(MainWindow);
        object? Call(string name, params object?[] values) => app.GetMethod(name, hidden)!.Invoke(window, values);
        void Set(string name, object value) => typeof(Settings).GetField(name, settings)!.SetValue(null, value);
        string ActiveView() => app.GetField("_view", hidden)!.GetValue(window)!.ToString()!;

        app.GetField("_forcedView", hidden)!.SetValue(window, null);
        var panelType = app.GetNestedType("Panel", BindingFlags.NonPublic)!;
        Call("SelectPanel", Enum.Parse(panelType, "None"));
        Set("_mode", IslandMode.Normal);
        Set("_lyrics", false);
        Set("_music", true);
        Set("_discordEnabled", false);
        Set("_bass", true);
        Set("_musicBassEarsOnly", false);
        Call("ShowIdleBass", true);

        var media = (MediaService)app.GetField("_media", hidden)!.GetValue(window)!;
        var lyrics = (LyricsService)app.GetField("_lyrics", hidden)!.GetValue(window)!;
        var playing = typeof(MediaService).GetProperty(nameof(MediaService.IsPlaying))!;
        var position = typeof(MediaService).GetField("_position", hidden)!;
        media.SetPreviewTrack("3 to 1");
        typeof(MediaService).GetField("_duration", hidden)!.SetValue(media, TimeSpan.FromSeconds(60));
        typeof(MediaService).GetField("_positionAt", hidden)!.SetValue(media, DateTime.UtcNow);
        typeof(MediaService).GetField("_rate", hidden)!.SetValue(media, 0d);
        playing.SetValue(media, true);
        Call("UpdateView");

        LyricsService.Line At(double seconds, string words) => new(TimeSpan.FromSeconds(seconds), words);
        LyricsService.Line[] cues = [At(1, "You don't need a- (gun)"), At(4, ""), At(10, "You don't need a- (don't you shoot me)"),
            At(12, ""), At(14, "Next phrase")];
        var candidateType = typeof(LyricsService).GetNestedType("Candidate", BindingFlags.NonPublic)!;
        var candidate = Activator.CreateInstance(candidateType, 60d, 14d, cues);
        var source = Array.CreateInstance(candidateType, 1);
        source.SetValue(candidate, 0);
        var found = Array.CreateInstance(candidateType.MakeArrayType(), 1);
        found.SetValue(source, 0);
        typeof(LyricsService).GetField("_found", hidden)!.SetValue(lyrics, found);

        string Caption(string name) => ((CompactLyric)app.GetField(name, hidden)!.GetValue(window)!).Text;
        void AtTime(double s, bool snap = false)
        {
            position.SetValue(media, TimeSpan.FromSeconds(s));
            Call("UpdateLyric", snap);
        }

        AtTime(2);
        if (ActiveView() != "Media" || Caption("_lyricBlock") != cues[0].Text)
            throw new Exception("Playing lyric did not appear in the solo island");
        AtTime(4.01);
        if (Caption("_lyricBlock") != "3 to 1")
            throw new Exception("The original long-gap title did not appear");
        AtTime(9.4, snap: true);
        if (Caption("_lyricBlock") != "3 to 1")
            throw new Exception("The title vanished before the next lyric, as in the reported recording");

        Set("_discordEnabled", true);
        Set("_discordVoice", true);
        Set("_discordMusicBubble", true);
        Set("_discordMusicState", (int)DiscordMusicState.Normal);
        Set("_lyrics", true);
        Call("UpdateView");
        await Task.Delay(525);
        AtTime(9.4, snap: true);
        if (Caption("_normalLyricBlock") != "3 to 1" || window.NormalMusicInfo.IsVisible)
            throw new Exception("Returning to the dock discarded the ongoing title or overlapped it with a second heading");
        Set("_discordEnabled", false);
        Call("UpdateView");
        AtTime(10.03);
        if (Caption("_lyricBlock") != cues[2].Text)
            throw new Exception("The title stayed after the next lyric entered");
        AtTime(12.1);
        if (Caption("_lyricBlock").Length != 0)
            throw new Exception("A short gap should be blank, as in the original");
        Console.WriteLine("PASS recording case: long-gap title survives repeated updates and a dock transition; short gap stays blank");

        Set("_lyrics", false);
        var art = new DrawingImage(new GeometryDrawing(Brushes.Crimson, null, new RectangleGeometry(new Rect(0, 0, 64, 64))));
        typeof(MediaService).GetProperty(nameof(MediaService.Art))!.SetValue(media, art);
        media.SetPreviewTrack("Бьёт бит");
        typeof(MediaService).GetField("_artist", hidden)!.SetValue(media, "IOWA");
        Call("OnMediaChanged");
        await Task.Delay(650);
        var card = (Rect)app.GetField("_pillRect", hidden)!.GetValue(window)!;
        double coverWidth = window.ArtSize.ScaleX * 64;
        if (ActiveView() != "Toast" || Math.Abs(card.Width - 340) > 2 || Math.Abs(card.Height - 68) > 2 ||
            Math.Abs(coverWidth - 44) > 2 || window.ToastTitle.Text != "Бьёт бит" || window.ToastArtist.Text != "IOWA" ||
            window.Art.ShowRim || window.CompactGlow.IsVisible || window.ToastTitle.FontSize != 14 || window.ToastArtist.FontSize != 12)
            throw new Exception($"Track card differs from original: view={ActiveView()}, card={card}, coverWidth={coverWidth:F1}");
        typeof(MediaService).GetField("_artist", hidden)!.SetValue(media, "IOWA · метаданные обновились");
        Call("OnMediaChanged");
        await Task.Delay(2800);
        if (ActiveView() == "Toast")
            throw new Exception("Updating the artist restarted the 3.2-second track notification");
        if (ActiveView() != "Media")
            throw new Exception("The compact lyrics island did not return after the notification");
        Console.WriteLine("PASS original card: 340 × 68, 44 DIP cover, 14/12 text; artist-only updates do not restart its timer");
    }
}
