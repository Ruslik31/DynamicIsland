using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DynamicIsland;

public partial class MainWindow
{
    const double BassBadgeWidth = 70, IdleWidthWithBass = 148;
    Rect _musicBassOverhang = Rect.Empty;
    static MainWindow() => BassMascot.AllowMotion = () => !Settings.GameMode && !Settings.Economy;

    BassMascot? _idleBass, _musicBass;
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
        SetDiscordBassSlot(VoiceBassSlot, enabled);
        SetDiscordBassSlot(VoiceBigBassSlot, enabled);
        VoiceChannelName.MaxWidth = enabled ? 220 : 290;
        VoiceGuildName.MaxWidth = enabled ? 156 : 200;
        if (_view is View.Voice or View.VoiceBig)
        {
            _morphing = true;
            UpdateTargets();
        }
    }

    static void SetDiscordBassSlot(Grid slot, bool enabled)
    {
        if (enabled && slot.Children.Count == 0)
            slot.Children.Add(new BassMascot { Width = BassBadgeWidth, Height = 34, IsHitTestVisible = false });
        else if (!enabled) slot.Children.Clear();
        slot.SetVisible(enabled);
    }

    void ShowIdleBass(bool enabled)
    {
        if (enabled && _idleBass == null)
        {
            _idleBass = (BassMascot)((DataTemplate)Resources["IdleBassMascot"]).LoadContent();
            IdleView.Children.Add(_idleBass);
            _musicBass = new BassMascot
            {
                Width = BassBadgeWidth, Height = 34 + BassMascot.RimHeadroom,
                CompactMusic = true, PeeksAboveRim = true, Meter = Eq,
                IsHitTestVisible = false, Visibility = Visibility.Collapsed
            };
            MusicBassLayer.Children.Add(_musicBass);
        }
        else if (!enabled && _idleBass != null)
        {
            IdleView.Children.Remove(_idleBass);
            _idleBass = null;
            if (_musicBass != null) MusicBassLayer.Children.Remove(_musicBass);
            _musicBass = null;
        }
        bool showIdle = _idleBass != null && !Settings.GameMode;
        _idleBass?.SetVisible(showIdle);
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

    void PlaceMusicBass(Rect pill)
    {
        _musicBassOverhang = Rect.Empty;
        if (_musicBass is not { IsVisible: true } bass) return;
        const double headroom = BassMascot.RimHeadroom;
        double left = pill.Right - bass.Width - 8;

        // The window starts at the monitor edge. With a small top gap, tuck the ears
        // inside instead of letting the monitor crop them.
        var toWindow = Island.TransformToAncestor(this);
        double rimY = toWindow.Transform(pill.TopLeft).Y;
        double unit = (toWindow.Transform(new Point(pill.Left, pill.Top + headroom)).Y - rimY) / headroom;
        double exposed = Math.Clamp((rimY - .5) / Math.Max(unit, MinScale), 0, headroom);
        Canvas.SetLeft(bass, left);
        Canvas.SetTop(bass, pill.Top - exposed);

        // Only add the narrow ear strip to the native region, not a second hit target.
        if (exposed > 0) _musicBassOverhang = new Rect(left + 8, pill.Top - exposed, bass.Width - 16, exposed);
    }
}
