using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DynamicIsland;

public partial class MainWindow
{
    const double BassBadgeWidth = 70, IdleWidthWithBass = 148;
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
                Width = BassBadgeWidth, Height = 34, CompactMusic = true, Meter = Eq,
                IsHitTestVisible = false, Visibility = Visibility.Collapsed
            };
            Shared.Children.Add(_musicBass);
        }
        else if (!enabled && _idleBass != null)
        {
            IdleView.Children.Remove(_idleBass);
            _idleBass = null;
            if (_musicBass != null) Shared.Children.Remove(_musicBass);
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
            _musicBass.SetVisible(ShowingMusicBass);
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
        if (_musicBass == null) return;
        Canvas.SetLeft(_musicBass, pill.Right - _musicBass.Width - 8);
        Canvas.SetTop(_musicBass, _barsCenterY.Value - _musicBass.Height / 2);
    }
}
