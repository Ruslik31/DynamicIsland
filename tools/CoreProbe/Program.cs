using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland;
using ZXing;
using ZXing.Common;

static class Program
{
    static int checks;
    static void Check(bool success, string name)
    {
        if (!success) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        checks++;
    }

    sealed class ManualTime : TimeProvider
    {
        public long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--lyrics-offline")) return LyricsOfflineProbe.Run();
        if (args.Contains("--mixer-modes")) return MixerModeProbe.Run();
        if (args.Contains("--activity-real-window")) return ActivityWindowProbe.Run();
        if (args.Contains("--preview")) return ViewProbe.Run();
        if (args.Contains("--pointer-lyric")) return PointerProbe.Run();
        if (args.Contains("--audio-device-readonly"))
        {
            using var audio = new AudioService();
            int channels = audio.Channels().Count;
            Console.WriteLine($"Windows exposed {channels} audio channels; volume callback registered: {audio.Listening}");
            return channels != 0 && !audio.Listening ? 1 : 0;
        }
        Check(Settings.ResolveBassCat(-1, true, false) && !Settings.ResolveBassCat(-1, true, true) &&
            Settings.ResolveBassCat(1, false, true) && !Settings.ResolveBassCat(0, true, false),
            "legacy selection migrates once; cat and ears then keep independent saved values");
        Check(!MainWindow.ShouldLeanMain(false, true) && !MainWindow.ShouldLeanMain(true, false) &&
            MainWindow.ShouldLeanMain(true, true) &&
            MainWindow.TrackDirection(-50, 0, leftNext: false) == -1 && MainWindow.TrackDirection(50, 0, leftNext: false) == 1 &&
            MainWindow.TrackDirection(-50, 0, leftNext: true) == 1 && MainWindow.TrackDirection(50, 0, leftNext: true) == -1 &&
            MainWindow.TrackDirection(10, 0, leftNext: false) == 0 && MainWindow.TrackDirection(-14, -600, leftNext: true) == 1,
            "main swipe is opt-in; both directions honor the same distance and fling threshold");
        Check(MainWindow.ChooseDockAxis(new System.Windows.Vector(-34, 24)) == MainWindow.DockAxis.Horizontal &&
            MainWindow.ChooseDockAxis(new System.Windows.Vector(11, 40)) == MainWindow.DockAxis.Vertical &&
            MainWindow.ChooseDockAxis(new System.Windows.Vector(2, 4)) == MainWindow.DockAxis.None &&
            MainWindow.DockDragOffset(MainWindow.DockAxis.Horizontal, new System.Windows.Vector(-1000, 1000), false).Y == 0 &&
            MainWindow.DockDragOffset(MainWindow.DockAxis.Vertical, new System.Windows.Vector(-1000, 1000), true).X == 0 &&
            !MainWindow.DockChangesLayout(MainWindow.DockAxis.Horizontal, new System.Windows.Vector(-100, 100), false) &&
            MainWindow.DockChangesLayout(MainWindow.DockAxis.Vertical, new System.Windows.Vector(5, 40), false) &&
            MainWindow.DockChangesLayout(MainWindow.DockAxis.Vertical, new System.Windows.Vector(5, -40), true),
            "locked direction keeps horizontal swipes level and reserves layout changes for deliberate vertical pulls");
        var dock = new System.Windows.Rect(-295, 64, 86, 34);
        var viewport = new System.Windows.Rect(-300, 0, 300, 100);
        var bounded = MainWindow.LimitDockOffset(dock, viewport, new System.Windows.Vector(-100, 100), fit: true);
        Check(bounded == new System.Windows.Vector(-5, 2), "companion drag respects left and bottom screen bounds with a negative monitor origin");
        var clock = new ManualTime();
        var timer = new Countdown(clock);
        timer.Start(TimeSpan.FromSeconds(60));
        clock.Seconds = 15;
        Check(timer.RemainingShare == .75, "timer uses monotonic elapsed time");
        timer.Toggle();
        clock.Seconds = 100;
        Check(!timer.IsRunning && timer.Remaining.TotalSeconds == 45, "pause");
        timer.Toggle();
        clock.Seconds = 148;
        Check(timer.Remaining == TimeSpan.Zero, "no negative time");
        timer.Start(TimeSpan.Zero);
        Check(!timer.IsActive, "empty timer");

        foreach (int hz in new[] { 30, 60, 120, 144, 240 })
        {
            var spring = new Spring(0) { Target = 300 };
            for (int i = 0; i < hz * 3; i++) spring.Advance(1d / hz);
            Check(spring.Value == 300 && spring.Velocity == 0 && !spring.Advance(.05), $"spring settles at {hz} Hz");
        }

        Check(PlayerBar.ParseTime("1:02:03")?.TotalSeconds == 3723, "long track");
        Check(PlayerBar.ParseTime("65:20")?.TotalSeconds == 3920, "total minutes");
        Check(PlayerBar.ParseTime("1:60") == null && PlayerBar.ParseTime("2147483647:00:00") == null, "invalid and overflowing times");
        var lines = LyricsService.Parse("[00:05.25][00:09]B\n[00:02]A\n[0:60]bad\n[0:" + new string('9', 400) + "]bad");
        Check(lines.Length == 3 && lines[0].Text == "A" && lines[1].Time.TotalSeconds == 5.25, "sorted LRC with malformed timestamps");

        var lyricCache = new LyricsCache<string>(2, 5, 12);
        lyricCache.Remember("first", "a", 2, 4);
        lyricCache.Remember("second", "b", 2, 4);
        Check(lyricCache.Find("first") == "a", "completed lyric result is reusable");
        lyricCache.Remember("third", "c", 2, 4);
        Check(lyricCache.Find("first") == null && lyricCache.Find("second") == "b", "lyrics cache evicts oldest track");
        lyricCache.Remember("long", "d", 5, 8);
        Check(lyricCache.Find("second") == null && lyricCache.Find("third") == null && lyricCache.Find("long") == "d",
            "lyrics cache bounds total retained lines");
        lyricCache.Remember("costly", "e", 1, 13);
        lyricCache.Remember("empty", "", 0, 0);
        Check(lyricCache.Find("costly") == null && lyricCache.Find("empty") == null, "oversize and empty lyrics are not cached");
        lyricCache.Remember("long", "updated", 1, 5);
        lyricCache.Remember("rich", "f", 1, 8);
        Check(lyricCache.Find("long") == null && lyricCache.Find("rich") == "f", "lyrics cache bounds retained text and replacement cost");
        lyricCache.Clear();
        Check(lyricCache.Find("rich") == null, "lyrics cache releases retained tracks on disposal");

        Check(ActivityService.FromCaption("explorer", "46% complete") is { Percent: 46, IsDownload: false } &&
            ActivityService.FromCaption("fdm", "7.5%") is { Percent: 7, IsDownload: true } &&
            ActivityService.FromCaption("unrelated", "46%") == null, "activities accept progress only from supported applications");
        var activityFolder = Directory.CreateTempSubdirectory("island-activity-");
        string incomplete = Path.Combine(activityFolder.FullName, "fixture.zip.part");
        string complete = Path.Combine(activityFolder.FullName, "ignored.zip");
        try
        {
            DateTime now = DateTime.UtcNow;
            File.WriteAllBytes(incomplete, [1, 2]);
            File.WriteAllBytes(complete, [3, 4]);
            File.SetLastWriteTimeUtc(incomplete, now);
            using var activity = new ActivityService();
            Check(activity.Downloads(activityFolder.FullName, now).Single() is { Name: "fixture.zip", IsDownload: true, Waiting: false },
                "activities show partial downloads, not completed files");
            Check(activity.Downloads(activityFolder.FullName, now.AddSeconds(6)).Single().Waiting &&
                !activity.Downloads(activityFolder.FullName, now.AddMinutes(1)).Any(),
                "activities mark stalled downloads and stop showing stale entries");
            File.AppendAllText(incomplete, "bytes");
            Check(activity.Downloads(activityFolder.FullName, now.AddMinutes(1)).Single() is { Waiting: false },
                "activities detect a growing partial download");
        }
        finally
        {
            File.Delete(incomplete);
            File.Delete(complete);
            activityFolder.Delete();
        }

        var place = Settings.ParsePlace(["City", "Region", "-25.6", "130.1"]);
        Check(place?.Latitude == -25.6 && place.Longitude == 130.1, "locale-independent coordinates");
        Check(Settings.ParsePlace(["x", "", "NaN", "1"]) == null && Settings.ParsePlace(["x", "", "0", "181"]) == null, "invalid coordinates");
        using var forecast = JsonDocument.Parse("""
            {"current":{"temperature_2m":-1.5,"apparent_temperature":-3.5,"wind_speed_10m":2.5,"weather_code":71,"is_day":0},
             "hourly":{"time":["2026-01-01T22:00","2026-01-01T23:00","2026-01-02T00:00","2026-01-02T01:00"],
             "temperature_2m":[0,null,-1,3],"weather_code":[1,1,95],"is_day":[1,0,0,0]}}
            """);
        var weather = WeatherService.Parse(forecast.RootElement);
        Check(weather is { Degrees: -2, Feels: -4, Wind: 3, Night: true, Sky: Sky.Snow }, "current weather rounding and classification");
        Check(weather.Hours is [{ At: 0, Degrees: -1, Sky: Sky.Storm, Night: true }], "partial forecast at midnight");

        var analyzer = new SpectrumAnalyzer(48000);
        var bands = new float[SpectrumAnalyzer.Bands];
        analyzer.Analyze(bands);
        Check(bands.All(x => x == 0), "spectrum silence");
        int Peak(double hz)
        {
            float[] tone = Enumerable.Range(0, 16384).Select(i => (float)Math.Sin(2 * Math.PI * hz * i / 48000)).ToArray();
            analyzer.Push(tone, tone.Length);
            analyzer.Analyze(bands);
            return Array.IndexOf(bands, bands.Max());
        }
        Check(Peak(150) < Peak(4000) && bands.All(float.IsFinite), "spectrum separates low and high tones");

        var qr = new BarcodeWriterPixelData { Format = BarcodeFormat.QR_CODE,
            Options = new EncodingOptions { Width = 256, Height = 256 } }.Write("island-probe");
        Check(QrReader.Decode(qr.Pixels, qr.Width, qr.Height) == "island-probe", "synthetic QR roundtrip");
        Check(QrReader.Read(Int32Rect.Empty) is null, "empty selection");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgr32, null,
            new byte[] { 0,0,255,0, 0,0,255,0, 0,0,255,0, 0,0,255,0 }, 8)));
        using var png = new MemoryStream();
        encoder.Save(png);
        png.Position = 0;
        var cover = CoverPalette.Decode(png);
        Check(cover.Art.IsFrozen && cover.Palette.Length > 0, "WPF cover decode and palette");

        var dispatcher = Dispatcher.CurrentDispatcher;
        using var media = new MediaService(dispatcher);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        // The live media manager belongs to a signed-in Windows desktop session.
        if (args.Contains("--headless"))
            Console.WriteLine("SKIP Windows media manager startup (headless)");
        else
        {
            var startup = media.StartAsync();
            var elapsed = Stopwatch.StartNew();
            while (!startup.IsCompleted && elapsed.Elapsed.TotalSeconds < 8)
                dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Check(startup.IsCompletedSuccessfully, "Windows media manager startup");
        }
        media.Dispose();
        media.Dispose();
        Check(!media.HasTrack && !media.IsPlaying && media.Position == TimeSpan.Zero && !media.SwitchSession(1), "media shutdown and repeated disposal");
        using var spectrum = new SpectrumService();
        spectrum.Dispose();
        spectrum.Active = true;
        Check(!spectrum.Active, "closed spectrum stays inactive");
        Console.WriteLine($"PASS {checks} core checks");
        return 0;
    }
}
