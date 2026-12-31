using System.Reflection;
using System.Windows;
using DynamicIsland;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

static class PlayerPolicyProbe
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    sealed class Output : IWheelAudio
    {
        public int MasterCalls, AppCalls;
        public AppVolumeResult Result;
        public void AdjustVolume(float delta) => MasterCalls++;
        public AppVolumeResult AdjustAppVolume(string id, float delta, out float level)
        {
            AppCalls++;
            level = .25f;
            return Result;
        }
    }

    public static async Task Run(MainWindow window, Type viewType)
    {
        var type = typeof(MainWindow);
        object? Call(string name, params object?[] values) => type.GetMethod(name, Hidden)!.Invoke(window, values);
        void Set(string name, object value) => typeof(Settings).GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, value);
        var media = (MediaService)type.GetField("_media", Hidden)!.GetValue(window)!;
        void Value(string name, object value) => typeof(MediaService).GetField(name, Hidden)!.SetValue(media, value);
        void Playing(bool value) => typeof(MediaService).GetProperty(nameof(MediaService.IsPlaying))!.SetValue(media, value);
        Set("_discordEnabled", false);
        Set("_music", true);
        Set("_lyrics", false);
        Set("_mode", IslandMode.Game);
        type.GetField("_forcedView", Hidden)!.SetValue(window, null);
        Call("SelectPanel", Enum.Parse(type.GetNestedType("Panel", BindingFlags.NonPublic)!, "None"));

        media.SetPreviewTrack("Game test");
        Value("_duration", TimeSpan.FromSeconds(60));
        Value("_rate", 0d);
        Playing(true);
        Set("_compactProgress", CompactProgress.Ring);
        Value("_position", TimeSpan.FromSeconds(15));
        Call("OnMediaChanged");
        await Task.Delay(450);
        var errors = new List<string>();
        void Check(bool success, string description)
        {
            if (!success) errors.Add(description);
            else Console.WriteLine("PASS " + description);
        }
        Check(window.ArtRing.Progress == .25, "Game mode displays ring progress at 25%");
        Playing(false);
        Value("_position", TimeSpan.FromSeconds(45));
        Call("OnMediaChanged");
        Check(window.ArtRing.Progress == .75, "Paused seek updates the ring");
        Set("_compactProgress", CompactProgress.Wash);
        double Wash() => (double)typeof(WashFill).GetField("_shownProgress", Hidden)!.GetValue(window.MiniWash)!;
        Value("_position", TimeSpan.FromSeconds(30));
        Call("OnMediaChanged");
        Check(Wash() == .5, "Paused seek updates the wash");
        Playing(true);
        media.SetPreviewTrack("Game test 2");
        Value("_position", TimeSpan.Zero);
        Call("OnMediaChanged");
        Check(Wash() == 0, "A new song resets the wash");
        Value("_position", TimeSpan.FromSeconds(12));
        Call("OnTick");
        Check(Wash() == .2, "Time advances without a media change notification");
        Check(!((FrameLoop)type.GetField("_eqLoop", Hidden)!.GetValue(window)!).Running &&
              !((SpectrumService)type.GetField("_spectrum", Hidden)!.GetValue(window)!).Active,
            "Game mode keeps spectrum capture and EQ frames off");
        Check(!media.Seekable, "A timeline with no permission must not offer seek");
        var audio = new Output();
        Set("_appVolume", true);
        Call("MorphTo", Enum.Parse(viewType, "MediaBig"));
        window.AdjustWheelVolume(1, audio);
        Check(audio.MasterCalls == 0 && audio.AppCalls == 1, "Missing app session cannot change master volume");
        var noSession = window.PlayerAlert.Text;
        audio.Result = AppVolumeResult.Failed;
        window.AdjustWheelVolume(-1, audio);
        Check(audio.MasterCalls == 0 && audio.AppCalls == 2 && noSession.Length > 0 &&
            window.PlayerAlert.Text.Length > 0 && window.PlayerAlert.Text != noSession,
            "A rejected volume write reports the failure and leaves master volume alone");
        audio.Result = AppVolumeResult.Applied;
        window.AdjustWheelVolume(-1, audio);
        Check(audio.MasterCalls == 0 && audio.AppCalls == 3 && window.PlayerAlert.Text == "", "A volume step stays on the app");
        Set("_appVolume", false);
        window.AdjustWheelVolume(1, audio);
        Check(audio.MasterCalls == 1 && audio.AppCalls == 3, "The explicit master setting still works");

        var playback = typeof(MediaService).GetMethod("ApplyPlayback", Hidden)!;
        bool Allow(bool enabled) => (bool)playback.Invoke(media, [Status.Paused, 1d, enabled])!;
        Allow(false);
        Check(Allow(true) && media.Seekable && Allow(false) && !media.Seekable,
            "Changing seek permission alone updates the transport");
        Value("_noTimeline", true);
        Value("_barFound", true);
        Check(media.Seekable, "The separate player bar works without a system timeline");
        Value("_barFound", false);
        Check(!media.Seekable, "A missing fallback bar cannot accept a seek");
        Value("_noTimeline", false);
        Allow(true);
        var submit = typeof(MediaService).GetMethod("SubmitPositionAsync", Hidden)!;
        Task Seek(Func<Task<bool>> send) => (Task)submit.Invoke(media,
            [typeof(MediaService).GetField("_seekVersion", Hidden)!.GetValue(media), TimeSpan.FromSeconds(35), send])!;
        var before = media.Position;
        await Seek(() => Task.FromResult(false));
        Check(window.PlayerAlert.Text.Length > 0 && media.Position == before, "A rejected seek is reported without changing the displayed position");
        var pending = new TaskCompletionSource<bool>();
        var first = Seek(() => pending.Task);
        Allow(false);
        Allow(true);
        pending.SetResult(true);
        await first;
        Check(media.Position == before, "An old seek cannot commit after permission was revoked");
        Call("MorphTo", Enum.Parse(viewType, "Karaoke"));
        var views = (System.Collections.IDictionary)type.GetField("_views", Hidden)!.GetValue(window)!;
        var karaoke = (KaraokeView)views[Enum.Parse(viewType, "Karaoke")]!;
        LyricsService.Line[] lines = [new(TimeSpan.Zero, "A")];
        void Sync() => karaoke.Update("A", media.Seekable, false, media.Duration, media.Position, 0, lines);
        Sync();
        string normalHint = karaoke.Hint.Text;
        await Seek(() => throw new InvalidOperationException());
        Sync();
        Check(karaoke.Hint.Text != normalHint && media.Position == before, "Karaoke keeps the rejected seek message across refreshes");
        await Seek(() => Task.FromResult(true));
        Check(media.Position == TimeSpan.FromSeconds(35), "Accepted seek commits the requested position");
        var lyricView = Enum.Parse(viewType, "Lyrics");
        Call("MorphTo", lyricView);
        await Task.Delay(500);
        var page = (FrameworkElement)views[lyricView]!;
        var notice = (FrameworkElement)page.FindName("LyricsPrivacy");
        var toggle = (FrameworkElement)page.FindName("LyricsSwitch");
        var sources = (FrameworkElement)page.FindName("SourceChips");
        double Bottom(FrameworkElement element) => element.TranslatePoint(new Point(0, element.ActualHeight), page).Y;
        Check(notice.IsVisible && notice.ActualHeight > 0 && Bottom(notice) <= toggle.TranslatePoint(default, page).Y &&
            Bottom(sources) <= page.ActualHeight && sources.IsVisible, "Before opt-in the data notice and catalogue choices fit on the lyrics page");
        if (errors.Count != 0) throw new Exception(string.Join(Environment.NewLine, errors));
    }
}
