using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DynamicIsland;

public partial class MainWindow
{
    const double MusicBassScale = 0.70;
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

    void SyncBass() => ShowIdleBass(Settings.Bass);

    void ShowIdleBass(bool enabled)
    {
        if (enabled && _idleBass == null)
        {
            _idleBass = (BassMascot)((DataTemplate)Resources["IdleBassMascot"]).LoadContent();
            IdleView.Children.Add(_idleBass);
            _musicBass = new BassMascot
            {
                Width = 65, Height = 34, CompactMusic = true, Meter = Eq,
                IsHitTestVisible = false, Visibility = Visibility.Collapsed,
                RenderTransform = new ScaleTransform(MusicBassScale, MusicBassScale)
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
        IdleClock.Margin = showIdle ? new Thickness(0, 0, 50, 0) : new Thickness(0);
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
                Child = new BassMascot { Width = 65, Height = 34, AnimateExpressions = false, IsHitTestVisible = false },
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

    void PlaceMusicBass(double eqWidth)
    {
        if (_musicBass == null) return;
        Canvas.SetLeft(_musicBass, EqMove.X + (eqWidth - _musicBass.Width * MusicBassScale) / 2);
        Canvas.SetTop(_musicBass, _barsCenterY.Value - _musicBass.Height * MusicBassScale / 2);
    }
}
