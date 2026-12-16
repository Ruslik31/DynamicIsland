using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland;

public partial class MainWindow
{
    const double BassBadgeWidth = 70, LargeCallBassScale = 1.35, SideMusicBassWidth = 112;

    Rect _sideBassOverhang = Rect.Empty, _bottomBassOverhang = Rect.Empty;
    Rect _bassOverhang = Rect.Empty;
    string? _discordBassAvatar;
    static MainWindow() => BassMascot.AllowMotion = () => !Settings.GameMode && !Settings.Economy;

    BassMascot? _idleBass, _musicBass, _discordBass, _sideMusicBass, _bottomMusicBass;
    bool HasCompanionBass => _musicBass != null && !Settings.GameMode && !IsConcealed &&
        WantsMusicBubble() && (Settings.DiscordMusicState != DiscordMusicState.Mini || _bubbleDropArmed);
    double NormalLyricInset => NormalLyricBox.Margin.Left + NormalLyricBox.Margin.Right;
    readonly BassRhythm _compactBassRhythm = new();
    bool _bassDancing;

    bool ShowingMusicBass => _musicBass != null && _view == View.Media && !IsConcealed &&
        !Settings.GameMode && !ShowingActivityRing;

    void Bass_Click(object sender, RoutedEventArgs e)
    {
        Settings.Bass = !Settings.Bass;
        SyncBass();
        RefreshLookPage();
    }

    void SyncBass()
    {
        ShowIdleBass(Settings.Bass);
        ShowDiscordBass(Settings.DiscordBass && !Settings.GameMode);
    }

    void DiscordBass_Click(object sender, RoutedEventArgs e)
    {
        Settings.DiscordBass = !Settings.DiscordBass;
        ShowDiscordBass(Settings.DiscordBass && !Settings.GameMode);
        SyncDiscordSwitches(true);
    }

    void ShowDiscordBass(bool enabled)
    {
        if (enabled && _discordBass == null)
        {
            _discordBass = new BassMascot
            {
                Width = BassBadgeWidth, Height = 34 + BassMascot.RimHeadroom,
                PeeksAboveRim = true, Tint = CoverPalette.AvatarGradient(null), IsHitTestVisible = false, Visibility = Visibility.Collapsed
            };
            BassLayer.Children.Add(_discordBass);
        }
        else if (!enabled && _discordBass != null)
        {
            BassLayer.Children.Remove(_discordBass);
            _discordBass = null;
            _discordBassAvatar = null;
        }
        VoiceBassSlot.Width = BassBadgeWidth;
        VoiceBassSlot.SetVisible(enabled);
        SyncDiscordBassAvatar();
        VoiceChannelName.MaxWidth = enabled ? 194 : 290;
        VoiceGuildName.MaxWidth = enabled ? 143 : 200;
        if (_view is View.Voice or View.VoiceBig)
        {
            _morphing = true;
            UpdateTargets();
        }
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
    }

    void ShowIdleBass(bool enabled)
    {
        if (enabled && _idleBass == null)
        {
            _idleBass = new BassMascot { Width = HostWidth, Height = HostHeight, ControlledPose = true,
                IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            BassLayer.Children.Add(_idleBass);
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
        else if (!enabled && _idleBass != null)
        {
            BassLayer.Children.Remove(_idleBass);
            _idleBass = null;
            if (_musicBass != null) BassLayer.Children.Remove(_musicBass);
            _musicBass = null;
            SideMusicBassLayer.Children.Clear();
            BottomMusicBassLayer.Children.Clear();
            _sideMusicBass = _bottomMusicBass = null;
        }
        bool showIdle = _idleBass != null && !Settings.GameMode;



        var lyricMargin = new Thickness(36, 0, showIdle ? 81 : 41, 0);
        if (LyricBox.Margin != lyricMargin)
        {
            LyricBox.Margin = lyricMargin;
            if (_view == View.Media) UpdateLyric(true);
        }

        double bottomInset = showIdle ? 81 : 41;
        if (NormalLyricBox.Margin.Right != bottomInset)
        {
            NormalLyricBox.Margin = new Thickness(36, 0, bottomInset, 0);
            NormalMusicInfo.Margin = new Thickness(36, 0, showIdle ? 81 : 34, 0);
            _bottomClipWidth = 0;
            if (BottomMusic.IsVisible) UpdateLyric(true);
        }
        SyncBassPreview();
        UpdateTargets();
        SyncEq();
        StartShapeLoop();
    }

    void SyncBassPreview()
    {
        if (!_views.ContainsKey(View.Look)) return;
        var slot = PageElement<Grid>(LookView, "BassPreviewSlot");
        if (_idleBass == null)
        {
            slot.Children.Clear();
            return;
        }
        if (slot.Children.Count == 0)
            slot.Children.Add(new Viewbox
            {
                Child = new BassMascot { Width = BassBadgeWidth, Height = 34, AnimateExpressions = false, IsHitTestVisible = false },
                Stretch = Stretch.Uniform, IsHitTestVisible = false
            });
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

    void PlaceCompanionBass(double sideWidth)
    {
        bool bottom = HasCompanionBass && BottomMusic.Visibility == Visibility.Visible && BottomMusic.Opacity > .01;
        bool side = HasCompanionBass && Bubble.Visibility == Visibility.Visible &&
            BubbleMusic.Opacity > .02 && sideWidth >= 106 && _normalTransition.Target < .5;
        _sideBassOverhang = PlaceCompanion(_sideMusicBass, SideMusicBassLayer, side, sideWidth);
        _bottomBassOverhang = PlaceCompanion(_bottomMusicBass, BottomMusicBassLayer, bottom, BottomMusic.Width);
        if (_sideMusicBass != null) _sideMusicBass.Opacity = BubbleBody.Opacity * BubbleMusic.Opacity;
        BubbleEq.SetVisible(!Settings.GameMode && !side);
        NormalEq.SetVisible(!Settings.GameMode && !bottom);
    }

    Rect PlaceCompanion(BassMascot? bass, Canvas layer, bool visible, double width)
    {
        if (bass == null) return Rect.Empty;
        bass.SetVisible(visible);
        if (!visible) return Rect.Empty;
        const double headroom = BassMascot.RimHeadroom;
        double left = width - 2 - bass.Width - 8;
        double room = RimRoom(layer, new Point(left, 0), headroom);
        double exposed = Math.Min(room, headroom);
        double now = _clock.Elapsed.TotalSeconds;
        bool animate = SystemParameters.ClientAreaAnimation && !Settings.Economy;
        var gesture = animate ? _gesture.At(now) : default;
        double blink = animate ? PulseAt(now - _blinkAt, BlinkSeconds) : 0;
        bass.Place(new(new Rect(0, headroom, bass.Width, 34), Math.Min(8.2, room + 2.5), 1, 0, 0,
            Math.Clamp(_bassSleep.Value, 0, 1), blink, 0, Gesture: gesture));
        Canvas.SetLeft(bass, left);
        Canvas.SetTop(bass, -exposed);
        return exposed > 0 ? new Rect(left + 8, -exposed, bass.Width - 16, exposed) : Rect.Empty;
    }

    double RimRoom(FrameworkElement layer, Point rim, double sample)
    {
        var toWindow = layer.TransformToAncestor(this);
        double rimY = toWindow.Transform(rim).Y;
        double unit = (toWindow.Transform(rim + new Vector(0, sample)).Y - rimY) / sample;
        return Math.Clamp((rimY - .5) / Math.Max(unit, MinScale), 0, 20);
    }

    void PlaceRimBass(Rect pill)
    {
        _bassOverhang = Rect.Empty;
        // Wait for enough room during the call morph before placing Bass beside the roster.
        bool voice = !IsConcealed && (_view switch
        {
            View.Voice => pill.Width >= _voiceWidth + 70,
            View.VoiceBig => pill.Width >= 336,
            _ => false
        });
        if (_discordBass is { } callBass && (callBass.Visibility == Visibility.Visible) != voice)
            callBass.SetVisible(voice);

        const double headroom = BassMascot.RimHeadroom;
        double room = RimRoom(Island, pill.TopLeft, headroom);
        PlaceAnimatedBass(pill, room);

        BassMascot? active = voice ? _discordBass : _musicBass;
        if (active is not { IsVisible: true } bass) return;
        bool largeCall = voice && _view == View.VoiceBig;
        if (voice)
        {
            bass.Width = largeCall ? BassBadgeWidth * LargeCallBassScale : BassBadgeWidth;
            bass.FaceScale = largeCall ? LargeCallBassScale : 1;
        }
        double inset = largeCall ? 16 : 8;
        double left = pill.Right - bass.Width - inset;
        double exposed = Math.Min(room, headroom);
        Canvas.SetLeft(bass, left);
        Canvas.SetTop(bass, pill.Top - exposed);

        // Only add the narrow ear strip to the native region, not a second hit target.
        if (exposed > 0) _bassOverhang = new Rect(left + 8, pill.Top - exposed, bass.Width - 16, exposed);
    }
}
