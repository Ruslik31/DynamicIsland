using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland;

public partial class MainWindow
{
    const double BassBadgeWidth = 70, IdleWidthWithBass = 148;
    Rect _bassOverhang = Rect.Empty;
    string? _discordBassAvatar;
    static MainWindow() => BassMascot.AllowMotion = () => !Settings.GameMode && !Settings.Economy;

    BassMascot? _idleBass, _musicBass, _discordBass;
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
        VoiceChannelName.MaxWidth = enabled ? 220 : 290;
        VoiceGuildName.MaxWidth = enabled ? 156 : 200;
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
            _idleBass = new BassMascot
            {
                Width = BassBadgeWidth, Height = 34 + BassMascot.RimHeadroom,
                PeeksAboveRim = true, IsHitTestVisible = false, Visibility = Visibility.Collapsed
            };
            BassLayer.Children.Add(_idleBass);
            _musicBass = new BassMascot
            {
                Width = BassBadgeWidth, Height = 34 + BassMascot.RimHeadroom,
                CompactMusic = true, PeeksAboveRim = true, Meter = Eq,
                IsHitTestVisible = false, Visibility = Visibility.Collapsed
            };
            BassLayer.Children.Add(_musicBass);
        }
        else if (!enabled && _idleBass != null)
        {
            BassLayer.Children.Remove(_idleBass);
            _idleBass = null;
            if (_musicBass != null) BassLayer.Children.Remove(_musicBass);
            _musicBass = null;
        }
        bool showIdle = _idleBass != null && !Settings.GameMode;

        IdleView.Width = showIdle ? IdleWidthWithBass : PillShapes[View.Idle].Width;
        IdleClock.Margin = showIdle ? new Thickness(0, 0, 67, 0) : new Thickness(0);
        var lyricMargin = new Thickness(36, 0, showIdle ? 81 : 41, 0);
        if (LyricBox.Margin != lyricMargin)
        {
            LyricBox.Margin = lyricMargin;
            if (_view == View.Media) UpdateLyric(true);
        }
        if (_view == View.Idle) UpdateTargets();
        SyncBassPreview();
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

    void SyncMusicBass()
    {
        if (_musicBass != null)
        {
            _musicBass.PlaybackActive = _media.IsPlaying;
            bool visible = ShowingMusicBass;
            if ((_musicBass.Visibility == Visibility.Visible) != visible)
            {
                _musicBass.SetVisible(visible);
                StartShapeLoop();
            }
        }
        if (!ShowingMusicBass || !_media.IsPlaying || !SystemParameters.ClientAreaAnimation ||
            Settings.Economy || Settings.GameMode) AdvanceMusicBass(false, 0);
    }

    void AdvanceMusicBass(bool playing, double dt)
    {
        bool dance = playing && ShowingMusicBass && SystemParameters.ClientAreaAnimation &&
            !Settings.Economy && !Settings.GameMode;
        if (dance)
        {
            _bassDancing = true;
            _musicBass!.Dance(_compactBassRhythm.Advance(Eq.Level(0), dt));
        }
        else if (_bassDancing)
        {
            _bassDancing = false;
            _compactBassRhythm.Reset();
            _musicBass?.Dance(default);
        }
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

        bool idle = _view == View.Idle && !IsConcealed && !Settings.GameMode && pill.Width >= 130;
        if (_idleBass is { } idleBass && (idleBass.Visibility == Visibility.Visible) != idle)
            idleBass.SetVisible(idle);

        BassMascot? active = voice ? _discordBass : idle ? _idleBass : _musicBass;
        if (active is not { IsVisible: true } bass) return;
        const double headroom = BassMascot.RimHeadroom;
        double inset = _view == View.VoiceBig ? 16 : 8;
        double left = pill.Right - bass.Width - inset;

        // The window starts at the monitor edge. With a small top gap, tuck the ears
        // inside instead of letting the monitor crop them.
        var toWindow = Island.TransformToAncestor(this);
        double rimY = toWindow.Transform(pill.TopLeft).Y;
        double unit = (toWindow.Transform(new Point(pill.Left, pill.Top + headroom)).Y - rimY) / headroom;
        double exposed = Math.Clamp((rimY - .5) / Math.Max(unit, MinScale), 0, headroom);
        Canvas.SetLeft(bass, left);
        Canvas.SetTop(bass, pill.Top - exposed);

        // Only add the narrow ear strip to the native region, not a second hit target.
        if (exposed > 0) _bassOverhang = new Rect(left + 8, pill.Top - exposed, bass.Width - 16, exposed);
    }
}
