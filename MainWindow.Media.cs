using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static DynamicIsland.Motion;

namespace DynamicIsland;

public partial class MainWindow
{
    const double FullCoverSize = 64, CoverRadius = 16;
    const double PausedCoverScale = 0.85;
    const double SkipMemorySeconds = 3;
    const double SourceSwitchCooldown = 0.25;
    const double EqFrameSeconds = 0.012;
    const double ToastSeconds = 3.2;
    const double PeakFallback = 0.4;
    const double IconBlur = 6;
    const string UnknownArtist = "Неизвестный исполнитель";
    static readonly Duration TintTime = Ms(450);

    readonly SpectrumService _spectrum = new();
    readonly float[] _bands = new float[SpectrumService.Bands];
    readonly SpectrumLevels _backdropLevels = new();
    readonly SolidColorBrush _accentBrush = new(Colors.White);
    readonly RadialGradientBrush _artGlowBrush = CreateArtGlowBrush();
    readonly Spring _coverLeft = new(0), _coverTop = new(0), _coverSize = new(FullCoverSize);
    readonly Spring _barsRight = new(0), _barsCenterY = new(0), _barsWidth = new(1), _barsHeight = new(1), _barsOpen = new(0);
    readonly Spring _coverScale = new(1);
    readonly Spring _coverSnapX = new(0, 200, 28), _coverSnapY = new(0, 200, 28);
    readonly Spring[] _spotSprings;
    readonly FrameLoop _eqLoop;
    ImageSource? _cover;
    Color[]? _rimPalette;
    string _lastTitle = "", _lastArtist = "";
    DateTime _lastPlayedAt = DateTime.MinValue;
    bool _shownPlaying;
    int _skipDirection = 1;
    double _skipAt = -SkipMemorySeconds;
    double _sourceSwitchedAt = -SkipMemorySeconds;
    string _source = "", _sourceName = "";

    Color AccentColor => Settings.Accent ?? _media.Accent;

    bool IsEqVisible => !IsConcealed && !Settings.GameMode &&
        (MediaSpots.ContainsKey(_view) || BubbleMusicShown || (Settings.CompactMusicAnimation && _media.IsPlaying));

    bool BubbleMusicShown => (_bubbleMusic.Target > 0 && _bubbleSplit.Target > 0) || _normalTransition.Target > 0;

    /// <summary>Во время звонка играющая музыка висит пузырём рядом с островом.</summary>
    bool WantsMusicBubble() => ShowsVoice && IsMediaActive && Settings.DiscordMusicBubble && _view != View.Media && _view != View.MediaBig && _view != View.Karaoke && _panel is not (Panel.Player or Panel.Karaoke);

    void OnMediaChanged()
    {
        string title = _media.HasTrack ? _media.Name : "";
        bool newTrack = title.Length > 0 && (title != _lastTitle || _media.Artist != _lastArtist);
        if (title.Length > 0 && _lastTitle.Length > 0 && (newTrack || _media.Source != _source))
            QueueBassShake();
        _lastArtist = _media.Artist;
        _lastTitle = title;

        bool asked = _clock.Elapsed.TotalSeconds - _sourceSwitchedAt < SkipMemorySeconds;
        string source = _media.Source;
        bool turned = source != _source && asked;
        if (source != _source) _sourceName = asked ? SourceApp.Name(source) : "";
        else if (newTrack && !asked) _sourceName = "";
        _source = source;

        string artist = string.IsNullOrWhiteSpace(_media.Artist) ? UnknownArtist : _media.Artist;
        TitleBig.Text = ToastTitle.Text = title;
        ArtistBig.Text = ToastArtist.Text = _sourceName.Length > 0 ? _sourceName + " · " + artist : artist;
        BubbleMusicTitle.Text = title;
        BubbleMusicArtist.Text = ArtistBig.Text;
        NormalMusicTitle.Text = title;
        NormalMusicArtist.Text = ArtistBig.Text;

        if (!ReferenceEquals(_cover, _media.Art))
        {
            _cover = _media.Art;
            int heading = _clock.Elapsed.TotalSeconds - _skipAt < SkipMemorySeconds ? _skipDirection : 1;
            Art.Show(_cover, heading);
            BubbleArt.Show(_cover, heading);
            NormalArt.Show(_cover, heading);
            PlayerCover.SetArt(_cover, MediaBigView.IsVisible);
            CompactGlow.SetArt(_cover, CompactGlow.IsVisible);
            BubbleGlow.SetArt(_cover, BubbleGlow.IsVisible);
            BottomMusicGlow.SetArt(_cover, BottomMusicGlow.IsVisible);
            SyncAccent();
        }

        if (_media.IsPlaying != _shownPlaying)
        {
            _shownPlaying = _media.IsPlaying;
            SwapIcons(_shownPlaying ? PlayIcon : PauseIcon, _shownPlaying ? PauseIcon : PlayIcon, MediaBigView.IsVisible);
        }
        if (_media.IsPlaying || turned) _lastPlayedAt = DateTime.UtcNow;

        // в звонке новый трек показывает сам пузырь музыки (его обложка меняется), а тост на три секунды втягивал бы пузырь в остров
        bool bubbleShowsIt = ShowsVoice && Settings.DiscordMusicBubble;
        if (Settings.Music && !Settings.GameMode && !bubbleShowsIt && (turned || (newTrack && _media.IsPlaying))) ShowTransient(View.Toast, ToastSeconds);
        TrackLyrics();
        UpdateView();
        UpdateLyric();
    }

    static void SwapIcons(FrameworkElement leave, FrameworkElement enter, bool animate)
    {
        Duration quick = Ms(animate ? 150 : 0), slow = Ms(animate ? 360 : 0);

        leave.RenderTransform.AnimateScale(new DoubleAnimation(0.5, quick) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } });
        leave.BeginAnimation(OpacityProperty, new DoubleAnimation(0, quick));

        enter.RenderTransform.AnimateScale(new DoubleAnimation(0.5, 1, slow) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 } });
        enter.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Ms(animate ? 200 : 0)));

        leave.Effect = enter.Effect = null;
        if (!animate) return;

        leave.AnimateBlur(0, IconBlur, quick);
        enter.AnimateBlur(IconBlur, 0, Ms(240));
    }

    void RememberSkip(int direction)
    {
        _skipDirection = direction;
        _skipAt = _clock.Elapsed.TotalSeconds;
    }

    void SwitchSource(int direction)
    {
        double now = _clock.Elapsed.TotalSeconds;
        if (now - _sourceSwitchedAt < SourceSwitchCooldown || !_media.SwitchSession(direction)) return;
        _sourceSwitchedAt = now;
        RememberSkip(direction);
    }

    void SyncRim()
    {
        Color[]? palette = ContextualRimPalette();
        if (SamePalette(_rimPalette, palette)) return;
        _rimPalette = palette;
        Body.Tint(palette, TintTime);
    }

    Color[]? ContextualRimPalette()
    {
        if (!Settings.Rim) return null;
        return _view switch
        {
            View.Media or View.Toast or View.MediaBig or View.Karaoke when _media.HasTrack && (_cover != null || Settings.Accent != null)
                => Settings.Accent is { } own ? CoverPalette.Around(own) : _media.Palette,
            View.Voice or View.VoiceBig when _musicBubbleWanted && _media.HasTrack && (_cover != null || Settings.Accent != null)
                => Settings.Accent is { } own ? CoverPalette.Around(own) : _media.Palette,
            View.Timer or View.TimerBig or View.TimerSet => [_timerTint.Color],
            View.Record or View.RecordBig => [_recordTint.Color],

            View.Charge => [_green.Color],
            View.Focus when _doNotDisturb == true => [_indigo.Color],
            _ => null,
        };
    }

    static bool SamePalette(Color[]? a, Color[]? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i]) return false;
        return true;
    }

    static RadialGradientBrush CreateArtGlowBrush()
    {
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new GradientStop(Colors.White.WithAlpha(0.75), 0));
        brush.GradientStops.Add(new GradientStop(Colors.White.WithAlpha(0.32), 0.52));
        brush.GradientStops.Add(new GradientStop(Colors.White.WithAlpha(0), 1));
        return brush;
    }

    void SyncCover()
    {
        bool player = _view == View.MediaBig;
        double to = player && !_media.IsPlaying ? PausedCoverScale : 1;
        if (to == _coverScale.Target) return;
        bool lively = player && to == 1;
        _coverScale.Tune(lively ? 260 : 240, lively ? 13 : 25);
        if (IsHidden(Shared)) _coverScale.Snap(to);
        else _coverScale.Target = to;
        StartShapeLoop();
    }

    void SyncAccent(bool animate = true)
    {
        Duration time = animate ? TintTime : Ms(0);
        Color accent = AccentColor;
        _accentBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(accent, time));
        _artGlowBrush.GradientStops[0].BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(accent.WithAlpha(0.75), time));
        _artGlowBrush.GradientStops[1].BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(accent.WithAlpha(0.32), time));
        _artGlowBrush.GradientStops[2].BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(accent.WithAlpha(0), time));
        Color[] palette = Settings.Accent is { } own ? CoverPalette.Around(own) : _media.Palette;
        Glow.Tint(palette, time);
        CompactGlow.Tint(palette, time);
        BubbleGlow.Tint(palette, time);
        BottomMusicGlow.Tint(palette, time);
        MiniWash.Tint(palette, time);
        PlayerMatrix.Tint(palette, time);
        PlayerLyricWait.Tint(palette, time);
        if (_views.ContainsKey(View.Look)) TintLookPreviews(palette);
        SyncRim();
    }

    void TintLookPreviews(Color[] palette)
    {
        foreach (var strip in new[] { BackdropStrip, CompactBackdropStrip })
            foreach (RadioButton tile in strip.Children)
                if (tile.Content is BackdropPreview preview) preview.Tint(palette);
    }

    void SyncBackdrop()
    {
        Backdrop backdrop = Settings.Backdrop;
        PlayerCover.SetVisible(!Settings.GameMode && backdrop == Backdrop.Cover);
        Glow.SetVisible(!Settings.GameMode && backdrop == Backdrop.Glow);
        PlayerMatrix.SetVisible(!Settings.GameMode && backdrop.HasFlag(Backdrop.Matrix));
        PlayerStars.SetVisible(!Settings.GameMode && backdrop.HasFlag(Backdrop.Stars));
        PlayerStars.AboveMatrix = backdrop.HasFlag(Backdrop.Matrix);
        SyncCompactAnimation();
    }

    void SyncCompactAnimation()
    {
        var kind = Settings.CompactBackdrop;
        if (kind == Backdrop.Cover && _cover == null) kind = Backdrop.Glow;
        CompactGlow.Configure(kind);
        BubbleGlow.Configure(kind);
        BottomMusicGlow.Configure(kind);
        UpdateCompactBackdropVisibility();
    }

    void UpdateCompactBackdropVisibility()
    {
        bool show = !Settings.GameMode && Settings.CompactMusicAnimation && _media.IsPlaying;
        CompactGlow.SetVisible(show && ShapeOf(_view).Height < CompactMaxHeight);
        BubbleGlow.SetVisible(show && Bubble.IsVisible);
        BottomMusicGlow.SetVisible(show && BottomMusic.IsVisible);
    }

    void SyncEq()
    {
        _spectrum.Active = IsEqVisible && _media.IsPlaying && !Settings.Economy;
        AimBass();
        AimDiscordBass(_clock.Elapsed.TotalSeconds);
        UpdateTickRate();
        if ((!ShowingMusicBass && !HasCompanionBass) || !_media.IsPlaying) AdvanceMusicBass(false, 0);
        Eq.SetVisible(!Settings.GameMode && !ShowingActivityRing && !ShowingMusicBass);
        ActivityHit.SetVisible(ShowingActivityRing);
        BubbleEq.SetVisible(!Settings.GameMode && _sideMusicBass is not { IsVisible: true });
        NormalEq.SetVisible(!Settings.GameMode && _bottomMusicBass is not { IsVisible: true });
        if (IsEqVisible) _eqLoop.Start();
        else _eqLoop.Stop();
    }

    bool AdvanceEq(double dt)
    {
        double now = _clock.Elapsed.TotalSeconds;
        bool playing = _media.IsPlaying;
        float[]? bands = !Settings.Economy && _spectrum.Read(_bands) ? _bands : null;
        double level = 0;
        if (bands == null)
        {
            float peak = _audio.Peak();
            level = peak < 0 ? PeakFallback : peak;
        }

        bool moving = Eq.Tick(bands, level, playing, now, dt);
        AdvanceMusicBass(playing, dt);
        // The eye bars follow the spectrum even when the beat detector does not trigger a dance.
        if (moving)
        {
            if (_musicBass is { IsVisible: true } beat) beat.InvalidateVisual();
            if (_sideMusicBass is { IsVisible: true } side) side.InvalidateVisual();
            if (_bottomMusicBass is { IsVisible: true } bottom) bottom.InvalidateVisual();
            if (ShowingMusicBass || HasCompanionBass)
                UpdateWindowRegion(VisualTreeHelper.GetDpi(this).DpiScaleY);
        }
        if (BubbleMusicShown)
        {
            if (BubbleEq.IsVisible) moving |= BubbleEq.Tick(bands, level, playing, now, dt);
            if (NormalEq.IsVisible) moving |= NormalEq.Tick(bands, level, playing, now, dt);
        }
        bool expandedSpectrum = Settings.Backdrop is Backdrop.Matrix or Backdrop.Stars or Backdrop.MatrixAndStars &&
            (PlayerMatrix.IsVisible || PlayerStars.IsVisible);
        if (expandedSpectrum || CompactGlow.UsesSpectrum || BubbleGlow.UsesSpectrum || BottomMusicGlow.UsesSpectrum)
            _backdropLevels.Follow(bands, Eq, playing, dt);
        moving |= Settings.Backdrop switch
        {
            Backdrop.Glow => Glow.Tick(Eq, now, dt),
            Backdrop.Cover => PlayerCover.Tick(Eq, playing, now, dt),
            _ => AdvanceBackdrop(playing, now, dt),
        };
        if (CompactGlow.IsVisible) moving |= CompactGlow.Tick(Eq, _backdropLevels, playing, now, dt);
        if (BubbleGlow.IsVisible) moving |= BubbleGlow.Tick(Eq, _backdropLevels, playing, now, dt);
        if (BottomMusicGlow.IsVisible) moving |= BottomMusicGlow.Tick(Eq, _backdropLevels, playing, now, dt);
        moving |= UpdateMiniProgress(playing, now, dt);
        return IsEqVisible && (playing || moving);
    }

    bool UpdateMiniProgress(bool playing = false, double now = 0, double dt = 0.016)
    {
        CompactProgress style = Settings.CompactProgress;
        bool hasProgress = _media.HasTrack && _media.Duration.TotalSeconds >= 1;
        double progress = hasProgress ? Math.Clamp(_media.Progress, 0, 1) : 0;

        bool wash = hasProgress && style == CompactProgress.Wash && (_view == View.Media || MiniWash.Visibility == Visibility.Visible);
        bool washMoving = MiniWash.Tick(Eq, progress, wash, playing, now, dt);

        bool ring = _view == View.Media && hasProgress && style == CompactProgress.Ring;
        if (ring) ArtRing.Progress = progress;
        UpdateArtRingOpacity(Math.Max(_coverSize.Value, 1));
        return washMoving;
    }

    void UpdateArtRingOpacity(double artSize)
    {
        bool ring = Settings.CompactProgress == CompactProgress.Ring && _view == View.Media
            && _media.HasTrack && _media.Duration.TotalSeconds >= 1;
        double compact = Math.Clamp(1 - (artSize - 22) / 14, 0, 1);
        ArtRing.Opacity = ring ? compact : 0;
    }

    bool AdvanceBackdrop(bool playing, double now, double dt)
    {
        Backdrop backdrop = Settings.Backdrop;
        bool moving = backdrop.HasFlag(Backdrop.Matrix) && PlayerMatrix.Tick(_backdropLevels);
        if (backdrop.HasFlag(Backdrop.Stars)) moving |= PlayerStars.Tick(_backdropLevels, playing, now, dt);
        return moving;
    }

    void FitMediaViews(double w, double h)
    {
        if (_view == View.Media)
        {
            MediaView.Width = w;
            CompactGlow.Width = w;
            MediaView.Height = Math.Max(h, PillShapes[View.Media].Height);
            CentreLyrics();
        }
        if (_view == View.Voice) VoiceView.Width = w;
        if (_view != View.MediaBig) return;

        MediaBigView.Height = Math.Max(h, PlayerHeight);
        PlayerLyricBox.Opacity = Math.Clamp((h - PlayerHeight) / PlayerLyricsHeight * 2 - 1, 0, 1);
    }

    void AimCoverAtWholePixels(MediaSpot rest, double restWidth)
    {
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleY;
        double left = (HostWidth - restWidth) / 2 + rest.CoverLeft;
        _coverSnapX.Target = Math.Round(left * dpi) / dpi - left;
        _coverSnapY.Target = Math.Round(rest.CoverTop * dpi) / dpi - rest.CoverTop;
    }

    void PlaceCoverAndBars(Rect pill)
    {
        double art = Math.Max(_coverSize.Value, 1), back = art * (1 - _coverScale.Value) / 2;
        ArtSize.ScaleX = ArtSize.ScaleY = Math.Max(art * _coverScale.Value, 1) / FullCoverSize;
        ArtMove.X = pill.Left + _coverLeft.Value + _coverSnapX.Value + back;
        ArtMove.Y = _coverTop.Value + _coverSnapY.Value + back;

        ArtRingMove.X = pill.Left + _coverLeft.Value + _coverSnapX.Value + (art - ArtRing.Width) / 2;
        ArtRingMove.Y = _coverTop.Value + _coverSnapY.Value + (art - ArtRing.Height) / 2;
        UpdateArtRingOpacity(art);

        double glowAlpha = Math.Clamp(_barsOpen.Value, 0, 1) * 0.34 * (_cover != null ? _coverScale.Value : 0);
        ArtGlow.Opacity = glowAlpha;
        ArtGlowScale.ScaleX = ArtGlowScale.ScaleY = Math.Max(_coverScale.Value, 0.5);
        ArtGlowMove.X = pill.Left + _coverLeft.Value + (art - ArtGlow.Width) / 2;
        ArtGlowMove.Y = _coverTop.Value + (art - ArtGlow.Height) / 2 + 4;

        double eqW = Math.Max(_barsWidth.Value, 1), eqH = Math.Max(_barsHeight.Value, 1);
        Eq.Width = eqW;
        Eq.Height = eqH;
        Eq.Open = _barsOpen.Value;
        EqMove.X = pill.Right - _barsRight.Value - eqW;
        EqMove.Y = _barsCenterY.Value - eqH / 2;
        ActivityMove.X = EqMove.X + (eqW - ActivityHit.Width) / 2;
        ActivityMove.Y = _barsCenterY.Value - ActivityHit.Height / 2;

    }

    void Play_Click(object sender, RoutedEventArgs e) => _media.TogglePlay();

    void Prev_Click(object sender, RoutedEventArgs e)
    {
        RememberSkip(-1);
        PrevIcon.Play();
        _media.Previous();
    }

    void Next_Click(object sender, RoutedEventArgs e)
    {
        RememberSkip(1);
        NextIcon.Play();
        _media.Next();
    }

    void Art_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressed && _view == View.MediaBig) SourceApp.BringToFront(_media.Source, _media.Title);
    }
}
