using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland;

public partial class MainWindow
{
    const double BassBadgeWidth = 70, LargeCallBassScale = 1.35, SideMusicBassWidth = 112;
    string? _discordBassAvatar;
    static MainWindow() => BassMascot.AllowMotion = () => !Settings.GameMode && !Settings.Economy;

    BassMascot? _idleBass, _musicBass, _discordBass, _sideMusicBass, _bottomMusicBass;
    readonly DiscordEarOverlay _discordEarOverlay = new();
    bool HasCompanionBass => _musicBass != null && !Settings.GameMode && !IsConcealed &&
        WantsMusicBubble() && Settings.DiscordMusicState != DiscordMusicState.Mini;
    double NormalLyricInset => NormalLyricBox.Margin.Left + NormalLyricBox.Margin.Right;
    readonly BassRhythm _compactBassRhythm = new();
    readonly Spring _companionBassGaze = new(0, 250, 28);
    int _companionBassHover;
    double _companionBassGreetAt = -1;
    bool HoveringAnimatedBass => HasCompanionBass ? _companionBassHover != 0 : _hovered;
    readonly DiscordBassMotion _discordBassMotion = new();
    static bool BassMotionAllowed => SystemParameters.ClientAreaAnimation && !Settings.Economy && !Settings.GameMode;
    bool HasVoiceBass => _discordBass != null && !IsConcealed &&
        (_view is View.Voice or View.VoiceBig || _returningToBottomMusic && ShowsVoice);
    bool _bassDancing;

    bool ShowingMusicBass => _musicBass != null && _view == View.Media && !IsConcealed &&
        !Settings.GameMode && !ShowingActivityRing;
    bool PausedMusicFace => _musicBass != null && !Settings.GameMode && _media.HasTrack && !_media.IsPlaying;
    bool MusicEarsWithoutFace => Settings.MusicBassEarsOnly && _idleBass == null && !PausedMusicFace;

    void MusicBassToggle_Click(object sender, RoutedEventArgs e)
    {
        Settings.Bass = !Settings.Bass;
        ShowIdleBass(Settings.Bass);
        RefreshLookPage();
    }

    void MusicEars_Click(object sender, RoutedEventArgs e)
    {
        Settings.MusicEarMode = (BassEarMode)PageElement<Segments>(LookView, "MusicEarSegments").PickUnderPointer();
        ShowIdleBass(Settings.Bass);
        RefreshLookPage();
    }

    void SyncBass()
    {
        ShowIdleBass(Settings.Bass);
        ShowDiscordBass(Settings.DiscordBass && !Settings.GameMode);
    }

    void DiscordBassToggle_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordBass = !Settings.DiscordBass;
        ShowDiscordBass(Settings.DiscordBass);
        SyncDiscordSwitches(true);
    }

    void DiscordEars_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordEarMode = (BassEarMode)DiscordEarSegments.PickUnderPointer();
        ShowDiscordBass(Settings.DiscordBass);
        SyncDiscordSwitches(true);
    }

    bool _discordBassFaceEnabled;

    void ShowDiscordBass(bool enabled)
    {
        bool show = !Settings.GameMode && (enabled || Settings.DiscordBassEarsOnly);
        if (show && _discordBass == null)
        {
            _discordBass = new BassMascot
            {
                Width = HostWidth, Height = HostHeight, ControlledPose = true,
                Tint = CoverPalette.AvatarGradient(null), IsHitTestVisible = false, Visibility = Visibility.Collapsed
            };
            BassLayer.Children.Add(_discordBass);
        }
        else if (!show && _discordBass != null)
        {
            BassLayer.Children.Remove(_discordBass);
            _discordBass = null;
            _discordBassAvatar = null;
            _discordEarOverlay.Hide();
        }
        VoiceBassSlot.Width = BassBadgeWidth;
        bool face = _discordBassFaceEnabled = show && enabled;
        VoiceBassSlot.SetVisible(face);
        SyncDiscordBassAvatar();
        SyncDiscordBassPreview();
        VoiceChannelName.MaxWidth = face ? 194 : 290;
        VoiceGuildName.MaxWidth = face ? 143 : 200;
        if (_view is View.Voice or View.VoiceBig)
        {
            _morphing = true;
            UpdateTargets();
        }
        else StartShapeLoop();
    }


    void SyncDiscordBassAvatar()
    {
        if (App.Preview || _discordBass is not { } mascot) return;
        string? url = _discord.Me?.Avatar;
        if (_discordBassAvatar == url) return;
        _discordBassAvatar = url;
        ApplyDiscordBassAvatar(null);
        void OnReady(BitmapSource image)
        {
            if (_discordBass == mascot && _discordBassAvatar == url) ApplyDiscordBassAvatar(image);
        }
        if (AvatarImages.Get(url, OnReady) is { } cached) OnReady(cached);
    }

    void ApplyDiscordBassAvatar(BitmapSource? image)
    {
        if (_discordBass is { } mascot) mascot.Tint = CoverPalette.AvatarGradient(image);
        SyncDiscordEarOverlay();
        SyncDiscordBassPreview();
    }

    void ShowIdleBass(bool enabled)
    {
        if (enabled && _idleBass == null)
        {
            _idleBass = new BassMascot { Width = HostWidth, Height = HostHeight, ControlledPose = true,
                IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            BassLayer.Children.Add(_idleBass);
        }
        else if (!enabled && _idleBass != null)
        {
            BassLayer.Children.Remove(_idleBass);
            _idleBass = null;
        }
        bool showMusic = enabled || Settings.MusicBassEarsOnly;
        if (showMusic && _musicBass == null)
        {
            _musicBass = new BassMascot
            {
                Width = BassBadgeWidth, Height = 34 + BassMascot.RimHeadroom,
                CompactMusic = true, PeeksAboveRim = true, ControlledPose = true, Meter = Eq,
                IsHitTestVisible = false, Visibility = Visibility.Collapsed
            };
            BassLayer.Children.Add(_musicBass);
            _sideMusicBass = MakeCompanionBass(SideMusicBassLayer);
            _bottomMusicBass = MakeCompanionBass(BottomMusicBassLayer);
        }
        else if (!showMusic && _musicBass != null)
        {
            BassLayer.Children.Remove(_musicBass);
            _musicBass = null;
            SideMusicBassLayer.Children.Clear();
            BottomMusicBassLayer.Children.Clear();
            _sideMusicBass = _bottomMusicBass = null;
        }
        SyncMusicBassLayout();
        SyncBassPreview();
        UpdateTargets();
        SyncEq();
        StartShapeLoop();
    }

    void SyncMusicBassLayout()
    {
        bool showMusicFace = _musicBass != null && !Settings.GameMode && !MusicEarsWithoutFace;

        var lyricMargin = new Thickness(36, 0, showMusicFace ? 65 : 41, 0);
        if (LyricBox.Margin != lyricMargin)
        {
            LyricBox.Margin = lyricMargin;
            if (_view == View.Media) UpdateLyric(true);
        }

        double bottomInset = showMusicFace ? 81 : 41;
        if (NormalLyricBox.Margin.Right != bottomInset)
        {
            NormalLyricBox.Margin = new Thickness(36, 0, bottomInset, 0);
            NormalMusicInfo.Margin = new Thickness(36, 0, showMusicFace ? 81 : 34, 0);
            _bottomClipWidth = 0;
            if (BottomMusic.IsVisible) UpdateLyric(true);
        }
    }

    void SyncBassPreview()
    {
        if (!_views.ContainsKey(View.Look)) return;
        var slot = PageElement<Grid>(LookView, "BassPreviewSlot");
        SyncBassPreviewSlot(slot, _idleBass != null || Settings.MusicBassEarsOnly,
            _idleBass == null, Settings.MusicSmallEars, null,
            Settings.MusicBassEarsOnly ? (Settings.MusicSmallEars ? 4 : 11) : null);
    }

    void SyncDiscordBassPreview() => SyncBassPreviewSlot(DiscordBassPreviewSlot,
        Settings.DiscordBass || Settings.DiscordBassEarsOnly || _discordBass != null,
        !_discordBassFaceEnabled, Settings.DiscordSmallEars, _discordBass?.Tint ?? CoverPalette.AvatarGradient(null),
        Settings.DiscordBassEarsOnly ? DiscordEarHeadroom : null);

    static void SyncBassPreviewSlot(Grid slot, bool visible, bool earsOnly, bool small, Brush? tint, double? earHeadroom = null)
    {
        if (!visible)
        {
            slot.Children.Clear();
            return;
        }
        var preview = (slot.Children.Count > 0 ? slot.Children[0] as Viewbox : null)?.Child as BassMascot;
        if (preview == null)
        {
            preview = new BassMascot
            {
                Width = BassBadgeWidth, Height = 34, ControlledPose = true,
                AnimateExpressions = false, IsHitTestVisible = false
            };
            slot.Children.Add(new Viewbox { Child = preview, Stretch = Stretch.Uniform, IsHitTestVisible = false });
        }
        preview.Tint = tint;
        preview.Place(new(new Rect(0, earsOnly ? 11 : 8, BassBadgeWidth, earsOnly ? 22 : 25), (earHeadroom ?? (small ? 4 : earsOnly ? 11 : 7)), 0, 0, 0, 0, 0, 0, EarsOnly: earsOnly));
    }

    void AdvanceMusicBass(bool playing, double dt)
    {
        bool dance = playing && (ShowingMusicBass || HasCompanionBass) && SystemParameters.ClientAreaAnimation &&
            !Settings.Economy && !Settings.GameMode;
        if (dance)
        {
            _bassDancing = true;
            ApplyMusicDance(_compactBassRhythm.Advance(Eq.Level(0), dt));
        }
        else if (_bassDancing)
        {
            _bassDancing = false;
            _compactBassRhythm.Reset();
            ApplyMusicDance(default);
        }
    }

    void ApplyMusicDance(BassRhythm.Frame frame)
    {
        _musicBass?.Dance(frame);
        _sideMusicBass?.Dance(frame);
        _bottomMusicBass?.Dance(frame);
    }

    BassMascot MakeCompanionBass(Canvas layer)
    {
        var bass = new BassMascot
        {
            Width = BassBadgeWidth, Height = 34 + BassMascot.RimHeadroom,
            CompactMusic = true, PeeksAboveRim = true, ControlledPose = true, Meter = Eq,
            IsHitTestVisible = false, Visibility = Visibility.Collapsed
        };
        layer.Children.Add(bass);
        return bass;
    }

    void TrackCompanionBassPointer(bool bottom, double? x)
    {
        int surface = bottom ? 2 : 1;
        double width = bottom ? BottomMusic.Width : BubbleMusic.Width;
        BassMascot? mascot = bottom ? _bottomMusicBass : _sideMusicBass;
        bool inside = mascot is { IsVisible: true } && x is { } at && at >= 0 && at <= width;
        if (!inside)
        {
            if (_companionBassHover != surface) return;
            _companionBassHover = 0;
            _companionBassGaze.Target = 0;
        }
        else
        {
            if (_companionBassHover != surface && BassMotionAllowed)
                _companionBassGreetAt = _clock.Elapsed.TotalSeconds;
            _companionBassHover = surface;
            _companionBassGaze.Target = Math.Clamp(2 * x!.Value / Math.Max(1, width) - 1, -1, 1);
        }
        AimBass();
        StartShapeLoop();
    }

    void PlaceCompanionBass(double sideWidth)
    {
        bool bottomTransition = _musicBass != null && !Settings.GameMode && !IsConcealed &&
            (_returningToBottomMusic || _fadingInBottomPlayer);
        bool sideTransition = _musicBass != null && !Settings.GameMode && !IsConcealed &&
            _growing && _view == View.MediaBig && _musicDockMode == DiscordMusicState.Compact && !_musicDockScreen.IsEmpty;
        bool bottom = (HasCompanionBass || bottomTransition) && BottomMusic.Visibility == Visibility.Visible && BottomMusic.Opacity > .01;
        bool side = (HasCompanionBass || sideTransition) && Bubble.Visibility == Visibility.Visible && BubbleBody.Opacity > .01 &&
            BubbleMusic.Opacity > .02 && sideWidth >= (MusicEarsWithoutFace ? 64 : 106) && _normalTransition.Target < .5;
        if (!side && _companionBassHover == 1) TrackCompanionBassPointer(false, null);
        if (!bottom && _companionBassHover == 2) TrackCompanionBassPointer(true, null);
        PlaceCompanion(_sideMusicBass, SideMusicBassLayer, side, sideWidth);
        PlaceCompanion(_bottomMusicBass, BottomMusicBassLayer, bottom, BottomMusic.Width);
        if (_sideMusicBass != null) _sideMusicBass.Opacity = BubbleBody.Opacity * BubbleMusic.Opacity;
        BubbleEq.SetVisible(!Settings.GameMode && (!side || MusicEarsWithoutFace));
        NormalEq.SetVisible(!Settings.GameMode && (!bottom || MusicEarsWithoutFace));
    }

    void PlaceCompanion(BassMascot? bass, Canvas layer, bool visible, double width)
    {
        if (bass == null) return;
        bass.SetVisible(visible);
        if (!visible) return;
        const double headroom = BassMascot.RimHeadroom;
        bool pause = PausedMusicFace, earsOnly = MusicEarsWithoutFace, span = Settings.MusicBassEarsOnly || pause;
        bass.Width = span ? width : BassBadgeWidth;
        double left = span ? 0 : width - 2 - bass.Width - 8;
        double room = RimRoom(layer, new Point(left, 0), headroom);
        double exposed = span ? 0 : Math.Min(room, headroom);
        double now = _clock.Elapsed.TotalSeconds;
        bool animate = SystemParameters.ClientAreaAnimation && !Settings.Economy;
        var gesture = animate ? _gesture.At(now) : default;
        double blink = animate ? PulseAt(now - _blinkAt, BlinkSeconds) : 0;
        var pose = new Rect(0, span ? 0 : headroom, bass.Width, 34);
        bool pointed = _companionBassHover == (ReferenceEquals(layer, BottomMusicBassLayer) ? 2 : 1);
        double smile = animate && pointed ? PulseAt(now - _companionBassGreetAt, GreetingSeconds) : 0;
        double gap = span ? EarGap(room, pause || Settings.MusicSmallEars) : Math.Min(SmallEarHeadroom, room + 2.5);
        bass.Place(new(pose, gap, 1, 0, pointed ? _companionBassGaze.Value : 0,
            pointed ? 0 : Math.Clamp(_bassSleep.Value, 0, 1), blink, smile,
            Gesture: pointed ? default : gesture, FaceX: span && !earsOnly ? width / 2 - 43 : 0,
            EarsOnly: earsOnly, PausedMusic: pause));
        Canvas.SetLeft(bass, left);
        Canvas.SetTop(bass, -exposed);
    }

    const double FullEarHeadroom = 20, SmallEarHeadroom = 8.2;
    // Keep the two compact Discord silhouettes from the earlier renderer, independent of screen clearance.
    const double DiscordShortEarHeadroom = 6.25, DiscordTallEarHeadroom = 8.2;
    static double DiscordEarHeadroom => Settings.DiscordSmallEars ? DiscordShortEarHeadroom : DiscordTallEarHeadroom;
    static double EarGap(double room, bool small) => small ? Math.Min(room, SmallEarHeadroom) : room;
    const double EarScreenInset = .5;

    double RimRoom(FrameworkElement layer, Point rim, double sample)
    {
        var toWindow = layer.TransformToAncestor(this);
        double rimY = toWindow.Transform(rim).Y;
        double unit = (toWindow.Transform(rim + new Vector(0, sample)).Y - rimY) / sample;
        return Math.Clamp((rimY - EarScreenInset) / Math.Max(unit, MinScale), 0, FullEarHeadroom);
    }


    void AimDiscordBass(double now)
    {
        bool voice = HasVoiceBass;
        bool speaking = voice && _discord.Voice.Members.Any(member => _discord.IsSpeaking(member.Id));
        _discordBassMotion.Aim(now, voice, voice && (_hovered || speaking), voice && _hovered);
    }

    void TickDiscordBass(double now)
    {
        AimDiscordBass(now);
        if (_discordBassMotion.Tick(now, BassMotionAllowed)) StartShapeLoop();
    }

    void SyncDiscordEarOverlay()
    {
        if (_discordBass is not { CanDrawEars: true } cat || _hwnd == IntPtr.Zero || IsConcealed)
        {
            _discordEarOverlay.Hide();
            return;
        }

        cat.ExternalEars = _discordEarOverlay.Update(_hwnd, this, BassLayer, cat, Root.Opacity);
    }

    void PlaceRimBass(Rect pill)
    {
        const double headroom = BassMascot.RimHeadroom;
        double room = RimRoom(Island, pill.TopLeft, headroom);
        PlaceAnimatedBass(pill, room);

        bool voice = HasVoiceBass;
        double now = _clock.Elapsed.TotalSeconds;
        bool rimEars = Settings.DiscordBassEarsOnly, earsOnly = !_discordBassFaceEnabled;
        Rect voicePill = _returningToBottomMusic ? _returnVoiceRim : pill;
        bool showCall = voice && !voicePill.IsEmpty;
        _discordBass?.SetVisible(showCall);
        if (showCall && _discordBass is { } call)
        {
            call.Opacity = _returningToBottomMusic ? ReturnVoiceLayer.Opacity : 1;
            double voiceRoom = _returningToBottomMusic ? RimRoom(Island, voicePill.TopLeft, headroom) : room;
            double compactWidth = ShapeOf(View.Voice).Width;
            double largeWidth = ShapeOf(View.VoiceBig).Width;
            double expanded = Math.Clamp((voicePill.Width - compactWidth) / Math.Max(1, largeWidth - compactWidth), 0, 1);
            call.FaceScale = 1 + (LargeCallBassScale - 1) * expanded;
            double badgeWidth = BassBadgeWidth * call.FaceScale;
            double badgeLeft = voicePill.Right - badgeWidth - 8 - 8 * expanded;
            double exposedCall = Math.Min(voiceRoom, headroom);
            // The one-avatar pill can spring slightly below its 64 DIP resting width.
            // Keep the ears drawable and centered without changing the body or its animation.
            double earWidth = Math.Max(voicePill.Width, BassMascot.MinimumPillWidth);
            double earLeft = voicePill.Left + (voicePill.Width - earWidth) / 2;
            var voiceRim = rimEars ? new Rect(earLeft, voicePill.Top, earWidth, 34)
                : new Rect(badgeLeft, voicePill.Top + headroom - exposedCall, badgeWidth, 34 - headroom);
            call.Place(new(voiceRim, rimEars ? DiscordEarHeadroom : headroom, 0, 0, _discordBassMotion.Gaze.Value,
                Math.Clamp(_discordBassMotion.Sleep.Value, 0, 1),
                BassMotionAllowed ? _discordBassMotion.Blink(now) : 0,
                BassMotionAllowed ? _discordBassMotion.Smile(now) : 0,
                Gesture: BassMotionAllowed ? _discordBassMotion.Gesture(now) : default,
                FaceX: rimEars && !earsOnly ? badgeLeft + badgeWidth / 2 - (voicePill.Left + voicePill.Width / 2) : 0,
                EarsOnly: earsOnly, PocketEars: !rimEars));

            return;
        }

        if (_musicBass is not { IsVisible: true } bass || Settings.MusicBassEarsOnly || PausedMusicFace) return;
        double left = pill.Right - bass.Width - 8;
        double exposed = Math.Min(room, headroom);
        Canvas.SetLeft(bass, left);
        Canvas.SetTop(bass, pill.Top - exposed);

    }
}
