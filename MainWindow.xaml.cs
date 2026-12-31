using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using static DynamicIsland.Motion;

namespace DynamicIsland;

public partial class MainWindow : Window
{
    enum View
    {
        Idle, Media, Timer, Record, Volume, Charge, Headset, Focus, Toast, Notice, MediaBig, IdleBig, TimerBig, TimerSet, RecordBig, RecordSet,
        Menu, Settings, Look, Shelf, Weather, Place, Qr, Update, Lyrics, Loading,
        Voice, VoiceBig, Message, Discord, DiscordVoice, DiscordMessages,
        Activities, Karaoke, Mixer, Modes, Activity,
    }

    enum Panel
    {
        None, Player, Timer, TimerSet, Record, Menu, Settings, Look, Shelf, Weather, Place, Qr, Update, Lyrics,
        Voice, Discord, DiscordVoice, DiscordMessages,
        Activities, Karaoke, Mixer, Modes,
    }

    readonly record struct PillShape(double Width, double Height, double Radius);

    static readonly Dictionary<View, PillShape> PillShapes = new()
    {
        [View.Idle] = new(118, 34, 17),
        [View.Media] = new(210, 34, 17),
        [View.Timer] = new(132, 34, 17),
        [View.Record] = new(132, 34, 17),
        [View.Volume] = new(250, 34, 17),
        [View.Charge] = new(230, 34, 17),
        [View.Headset] = new(320, 64, 29),
        [View.Focus] = new(236, 34, 17),
        [View.Toast] = new(TrackToastWidth, TrackToastHeight, 30),
        [View.Notice] = new(320, 64, 29),
        [View.Karaoke] = new(380, 400, 36),
        [View.MediaBig] = new(380, PlayerHeight, 40),
        [View.IdleBig] = new(320, 124, 38),
        [View.TimerBig] = new(330, 92, 40),
        [View.TimerSet] = new(350, 190, 38),
        [View.RecordBig] = new(340, 92, 40),
        [View.RecordSet] = new(320, 92, 40),
        [View.Menu] = new(300, 504, 34),
        [View.Mixer] = new(380, 140, 34),
        [View.Settings] = new(320, 537, 34),
        [View.Modes] = new(368, 330, 34),
        [View.Activities] = new(340, 172, 34),
        [View.Activity] = new(242, 34, 17),
        [View.Look] = new(352, LookHeight, 34),
        [View.Shelf] = new(380, 136, 34),
        [View.Weather] = new(340, 190, 34),
        [View.Place] = new(320, 200, 34),
        [View.Qr] = new(320, 104, 34),
        [View.Update] = new(320, 150, 34),
        [View.Lyrics] = new(352, 396, 34),
        [View.Loading] = new(118, 34, 17),
        [View.Voice] = new(64, 34, 17),
        [View.VoiceBig] = new(360, 170, 38),
        [View.Message] = new(340, 72, 31),
        [View.Discord] = new(300, 340, 34),
        [View.DiscordVoice] = new(340, 456, 34),
        [View.DiscordMessages] = new(340, 298, 34),
    };

    readonly record struct MediaSpot(
        double CoverLeft, double CoverTop, double CoverSize,
        double BarsRight, double BarsCenterY, double BarsWidth, double BarsHeight, double BarsOpen)
    {
        public double[] Values => [CoverLeft, CoverTop, CoverSize, BarsRight, BarsCenterY, BarsWidth, BarsHeight, BarsOpen];
    }

    static readonly Dictionary<View, MediaSpot> MediaSpots = new()
    {
        [View.Media] = new(7, 6, 22, 13, 17, 21, 16, 0),
        [View.Toast] = new(12, 12, 44, 20, 34, 23, 20, 0),
        [View.MediaBig] = new(20, 20, 64, 22, 52, 38, 26, 1),
    };

    static readonly View[] MenuPages = [View.Discord, View.Mixer, View.Settings, View.Look, View.TimerSet, View.TimerBig, View.RecordSet, View.RecordBig, View.Shelf, View.Weather, View.Qr];

    static readonly View[] SettingsPages = [View.Update, View.Lyrics, View.Activities, View.Modes];

    static readonly View[] DiscordPages = [View.DiscordVoice, View.DiscordMessages];

    static readonly View[] WeatherPages = [View.Place];

    const double HostWidth = 620, HostHeight = 592;
    const double CompactMaxHeight = 40;
    const double BarelyVisible = 0.05;
    const double IntroScale = 0.3, IntroOffset = -50;
    static readonly TimeSpan IdleTick = TimeSpan.FromMilliseconds(500);
    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(100);
    static readonly TimeSpan PausedMediaLinger = TimeSpan.FromSeconds(30);
    static TimeSpan CollapseDelay => Settings.CollapseDelayTime;
    static readonly TimeSpan LongCollapseDelay = TimeSpan.FromSeconds(2.5);
    const double TrackToastWidth = 340, TrackToastHeight = 68;
    static readonly TimeSpan AwayDuration = TimeSpan.FromSeconds(5);

    readonly Dictionary<View, FrameworkElement> _views, _backdrops;
    readonly SolidColorBrush _dim, _orange, _green, _red, _indigo, _shelfTint;
    readonly AudioService _audio = new();
    readonly MediaService _media;
    readonly DiscordService _discord;
    readonly LyricsService _lyrics = new();
    readonly NetworkService _network;
    readonly Updater _updater = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly DispatcherTimer _ticker = new() { Interval = TickInterval };
    readonly DispatcherTimer _updateCheckTimer = new();
    readonly DelayedAction _transientTimeout, _collapseTimeout, _awayTimeout;
    double _shrinkGraceUntil;
    readonly View? _forcedView;
    readonly double _forcedTimerSeconds;
    readonly int _forcedHeadsetCharge;

    Version? _notifiedUpdateVersion;
    View _view = View.Idle;
    View? _transientView;
    Panel _selectedPanel;
    Panel _panel
    {
        get => _selectedPanel;
        set
        {
            if (_selectedPanel == value) return;
            _selectedPanel = value;
            _outsideClick?.SetActive(value != Panel.None);
        }
    }

    OutsideClick? _outsideClick;
    bool _hovered, _pressed, _hiddenByFullscreen, _sentAway, _musicBubbleWanted;
    IntPtr _hwnd;
    long _nextHeadset, _nextScreenCheck, _nextClock;

    public MainWindow()
    {
        InitializeComponent();
        Width *= LargestScale / 100.0;
        Height = Height * LargestScale / 100.0 + LargestGap;

        _dim = BrushResource("Dim");
        _orange = BrushResource("Orange");
        _green = BrushResource("Green");
        _red = BrushResource("Red");
        _indigo = BrushResource("Indigo");

        _views = new()
        {
            [View.Idle] = IdleView,
            [View.Activity] = ActivityView,
            [View.Media] = MediaView,
            [View.Timer] = TimerView,
            [View.Record] = RecordView,
            [View.Volume] = VolumeView,
            [View.Charge] = ChargeView,
            [View.Headset] = HeadsetView,
            [View.Focus] = FocusView,
            [View.Toast] = ToastView,
            [View.Notice] = NoticeView,
            [View.MediaBig] = MediaBigView,
            [View.IdleBig] = IdleBigView,
            [View.TimerBig] = TimerBigView,
            [View.TimerSet] = TimerSetView,
            [View.RecordBig] = RecordBigView,
            [View.RecordSet] = RecordSetView,
            [View.Menu] = MenuView,
            [View.Place] = PlaceView,
            [View.Qr] = QrView,
            [View.Loading] = LoadingView,
            [View.Voice] = VoiceView,
            [View.VoiceBig] = VoiceBigView,
            [View.Message] = MessageView,
            [View.Discord] = DiscordPage,
            [View.DiscordVoice] = DiscordVoicePage,
            [View.DiscordMessages] = DiscordMessagesPage,
        };
        _backdrops = new()
        {
            [View.Media] = MiniWash,
            [View.MediaBig] = MediaBigBackdrop,
            [View.IdleBig] = ClockGlow,
            [View.RecordBig] = RecordBackdrop,
            [View.Weather] = WeatherBackdrop,
        };
        _spotSprings = [_coverLeft, _coverTop, _coverSize, _barsRight, _barsCenterY, _barsWidth, _barsHeight, _barsOpen];
        _springs =
        [
            _width, _height, _radius, _scale, _offsetY, _userScale, _topGap, _trackLean, _bubbleSplit, _bubbleScale, _bubbleGrow, _islandShift, _islandShiftY, _bubbleDrag, _bubbleDragY, _musicBubbleWidth, _bubbleMusic, _bubbleRecord, _bubbleTimer, _bubbleShelf, _bubbleUpdate, _shelfBubbleWidth, _normalTransition, _bottomMusicScale, _bottomMusicWidth,
            _bassShown, _bassMusic, _bassClock, _bassGaze, _bassSleep, _discordBassMotion.Sleep, _discordBassMotion.Gaze, _companionBassGaze, _pullHandleAlpha, _pullHandleWidth, _pullHandleHeight, _pullHandleOffsetY, _pullHandleDriftX, _edgeShown, _edgePull,
            _shelfScroll, _lookScroll, _updateNotesScroll, _volumeOvershoot, _moveX, _coverScale, _coverSnapX, _coverSnapY, _lyricSnapX, _lyricSnapY, .. _spotSprings,
        ];
        _timerTint = new SolidColorBrush(_orange.Color);
        _recordTint = new SolidColorBrush(_red.Color);
        _shelfTint = new SolidColorBrush(_indigo.Color);
        _lyricBlock = LyricA;
        _normalLyricBlock = NormalLyricA;

        _forcedView = App.Preview ? View.VoiceBig : Enum.TryParse(Argument("--view"), true, out View forced) ? forced : null;
        _forcedTimerSeconds = double.TryParse(Argument("--timer"), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) ? seconds : 0;
        _forcedHeadsetCharge = int.TryParse(Argument("--headset"), out int charge) ? Math.Clamp(charge, 0, 100) : Headset.Unknown;

        _shapeLoop = new FrameLoop(AdvanceShape);
        _glass = new Glass(this);
        // Match upstream's real elapsed-time clock for the spectrum and Bass rhythm.
        _eqLoop = new FrameLoop(AdvanceEq, EqFrameSeconds, useWallClock: true);
        _seekLoop = new FrameLoop(AdvanceSeek);
        SeekArea.MouseEnter += (_, _) => WakeSeek();
        SeekArea.MouseLeave += (_, _) => WakeSeek();
        SeekArea.SizeChanged += (_, _) => WakeSeek();
        _partLoop = new FrameLoop(AdvanceLyricParting);
        _transientTimeout = new DelayedAction(EndTransient);
        _collapseTimeout = new DelayedAction(Collapse);
        _awayTimeout = new DelayedAction(ReturnFromAway);
        _hideAtEdge = new DelayedAction(HideAtEdge);
        _overshootTimeout = new DelayedAction(ReleaseVolumeOvershoot);
        _dragLeaveTimeout = new DelayedAction(OnDragLeft);
        _placeSearch = new DelayedAction(SearchPlaces);

        _media = new MediaService(Dispatcher);
        _media.Changed += OnMediaChanged;
        _media.SeekRejected += OnSeekRejected;
        _discord = new DiscordService(Dispatcher);
        PrepareDiscord();
        _lyrics.Changed += OnLyricsChanged;
        _network = new NetworkService(Dispatcher);
        _network.Changed += OnNetworkChanged;
        _updater.Changed += () => Dispatcher.InvokeAsync(() =>
        {
            RefreshUpdatePage();
            UpdateTargets();
        });
        _shelf = new Shelf(Dispatcher);
        _shelf.Changed += SyncShelf;
        _shelf.PictureLoaded += OnShelfPictureLoaded;
        _obs.Changed += OnObsChanged;
        _obs.Saved += OnRecordingSaved;
        _weather.Changed += SyncWeather;

        PrepareViews();
        ApplyTimerTint();
        ApplyRecordTint();
        ApplyShelfTint();
        TuneDragSprings(false);
        _ticker.Tick += (_, _) => OnTick();
        Loaded += OnLoaded;
        Deactivated += OnDeactivated;
    }

    static void PrepareView(FrameworkElement view)
    {
        view.RenderTransformOrigin = new Point(0.5, 0.5);
        view.RenderTransform = CreateViewTransforms();
        view.Visibility = Visibility.Collapsed;
        view.Opacity = 0;
    }

    void PrepareViews()
    {
        foreach (FrameworkElement view in _views.Values) PrepareView(view);
        foreach (FrameworkElement backdrop in _backdrops.Values)
        {
            backdrop.Visibility = Visibility.Collapsed;
            backdrop.Opacity = 0;
        }
        IdleView.Visibility = Visibility.Visible;
        IdleView.Opacity = 1;

        Shared.RenderTransform = CreateViewTransforms();
        ArtSpot.Clip = Squircle.Of(new Rect(0, 0, FullCoverSize, FullCoverSize), CoverRadius);
        ArtGlow.Fill = _artGlowBrush;
        ArtRing.Accent = _accentBrush;
        LyricBox.CacheMode = _lyricCache;
        Eq.Fill = BubbleEq.Fill = NormalEq.Fill = _accentBrush;
        Eq.Dots = BubbleEq.Dots = NormalEq.Dots = Settings.Dots;
        SeekLines.Accent = _accentBrush;
        SeekPlain.Glow = SeekLines.Glow = Settings.SeekGlow;
        PlayerMatrix.Rounding = PillShapes[View.MediaBig].Radius;
        SyncBackdrop();
        SyncTimerPresets();
        foreach (FrameworkElement icon in new FrameworkElement[] { PlayIcon, PauseIcon, TimerPlayIcon, TimerPauseIcon })
        {
            icon.RenderTransformOrigin = new Point(0.5, 0.5);
            icon.RenderTransform = new ScaleTransform(1, 1);
        }
    }

    bool MusicOn => Settings.Music && _media.HasTrack;

    bool IsMediaActive => MusicOn && (_media.IsPlaying || DateTime.UtcNow - _lastPlayedAt < PausedMediaLinger);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        Native.HideFromTaskSwitcher(_hwnd);
        if (App.Preview) return;
        var source = HwndSource.FromHwnd(_hwnd);
        if (Native.RegisterShellHook(_hwnd)) source.AddHook(OnShellMessage);
        _outsideClick = new OutsideClick(source, DismissOutside);
        _outsideClick.SetActive(_panel != Panel.None);
        Closed += (_, _) => _outsideClick.Dispose();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        ApplyShape();
    }

    static string? Argument(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }

    SolidColorBrush BrushResource(string key) => (SolidColorBrush)FindResource(key);

    IntPtr OnShellMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (Native.MediaKeyOf(msg, wParam, lParam))
        {
            case Native.MediaKey.VolumeUp when IsVolumeAtLimit(true):
                OvershootVolume(true);
                break;
            case Native.MediaKey.VolumeDown when IsVolumeAtLimit(false):
                OvershootVolume(false);
                break;
            case Native.MediaKey.NextTrack:
                RememberSkip(1);
                NextIcon.Play();
                break;
            case Native.MediaKey.PreviousTrack:
                RememberSkip(-1);
                PrevIcon.Play();
                break;
        }
        return IntPtr.Zero;
    }

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        CenterOnScreen();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        if (!App.Preview) _audio.VolumeChanged += OnVolumeChanged;
        Application.Current.Exit += (_, _) =>
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _audio.VolumeChanged -= OnVolumeChanged;
            _ticker.Stop();
            _updateCheckTimer.Stop();
            _placeSearch.Cancel();
            _hideAtEdge.Cancel();
            _searching?.Cancel();
            _shapeLoop.Stop();
            _eqLoop.Stop();
            _seekLoop.Stop();
            _partLoop.Stop();
            Safely(_discordEarOverlay.Dispose);
            Safely(_media.Dispose);
            Safely(_network.Dispose);
            Safely(_weather.Dispose);
            Safely(_lyrics.Dispose);
            Safely(StopActivityReader);
            Safely(_spectrum.Dispose);
            Safely(_audio.Dispose);
        };
        UpdateClock();
        UpdateSwitches(false);
        RefreshLookPage();
        SyncBass();
        RefreshUpdatePage();
        SyncAccent(false);
        SyncShelf();
        SyncRecord();
        SyncWeather();
        SyncGlass(false);
        PlayIntro();
        _ticker.Start();
        SyncActivityReader();
        if (App.Preview)
        {
            _discord.StartDemo(withMessage: false);
            if (!App.PreviewAutoExit) return;
            if (Environment.GetCommandLineArgs().Contains("--motion"))
            {
                for (int i = 0; i < 4; i++)
                {
                    await Task.Delay(1200);
                    MorphTo(View.Voice);
                    await Task.Delay(1200);
                    MorphTo(View.VoiceBig);
                }
                await Task.Delay(1000);
            }
            else await Task.Delay(TimeSpan.FromSeconds(10));
            bool shown = _view == View.VoiceBig && VoiceBigView.IsVisible && VoiceMembers.Children.Count > 0;
            Application.Current.Shutdown(shown ? 0 : 1);
            return;
        }
        if (_forcedTimerSeconds > 0) StartTimer(TimeSpan.FromSeconds(_forcedTimerSeconds));
        if (_forcedHeadsetCharge >= 0)
            ShowHeadset("AirPods Pro", Enum.TryParse(Argument("--gadget"), true, out Gadget.Model model) ? model : Gadget.Model.Earbuds,
                _forcedHeadsetCharge, _forcedHeadsetCharge <= HeadsetLowPercent);

        try { await _media.StartAsync(); }
        catch (Exception ex) { App.Log(ex); }
        if (Dispatcher.HasShutdownStarted) return;
        try { await _network.StartAsync(); }
        catch (Exception ex) { App.Log(ex); }
        if (Dispatcher.HasShutdownStarted) return;
        _obs.Start();
        StartDiscord();
        StartUpdateChecks();
    }

    void StartUpdateChecks()
    {
        _updateCheckTimer.Tick += async (_, _) =>
        {
            ScheduleUpdateChecks(first: false);
            if (Settings.UpdateMinutes == 0) return;
            await CheckForUpdateSilentlyAsync();
        };
        ScheduleUpdateChecks(first: true);
    }

    void ScheduleUpdateChecks(bool first)
    {
        _updateCheckTimer.Stop();
        if (Settings.UpdateMinutes == 0) return;
        _updateCheckTimer.Interval = first
            ? TimeSpan.FromSeconds(5)
            : TimeSpan.FromMinutes(Settings.UpdateMinutes);
        _updateCheckTimer.Start();
    }

    async Task CheckForUpdateSilentlyAsync()
    {
        try
        {
            await _updater.CheckAsync();
            if (_updater.State == Updater.Stage.Available && _updater.LatestVersion is { } latest)
            {
                if (_notifiedUpdateVersion != latest)
                {
                    _notifiedUpdateVersion = latest;
                    Notify(
                        Glyph.Update,
                        _orange,
                        $"Обновление v{latest}",
                        "Нажмите, чтобы обновить остров",
                        seconds: 8,
                        open: () => ShowPanel(Panel.Update));
                }
            }
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(CenterOnScreen);

    void CenterOnScreen()
    {
        _display = ChooseDisplay(Native.Displays(), App.Preview ? "" : Settings.Monitor, Native.ActiveMonitor(_hwnd), _display?.Handle);
        PlaceWindow(Math.Max(_width.Value, MinPillSize));
        _glass.Place();
        UpdateTargets();
        if (_view == View.Modes) ModesPage.RefreshMonitor();
        if (!App.Preview) CheckFullscreen();
    }

    void PlayIntro()
    {
        _scale.Value = IntroScale;
        _offsetY.Value = IntroOffset;
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ms(260)));
        UpdateView();
        UpdateTargets();
    }

    void FinishUpdate()
    {
        ((App)Application.Current).PendingUpdate = _updater;
        try
        {
            _ticker.Stop();
            _updateCheckTimer.Stop();
            Safely(() => _alarm.Stop());
            Safely(() => _discord.Dispose());
        }
        finally { Application.Current.Shutdown(); }
    }

    void Exit()
    {
        _ticker.Stop();
        _updateCheckTimer.Stop();
        _alarm.Stop();
        _discord.Dispose();
        _pointerLyric?.ShowLine("", 0, 0);
        _glass.Hide();
        var fade = new DoubleAnimation(0, Ms(220));
        fade.Completed += (_, _) => Application.Current.Shutdown();
        Root.BeginAnimation(OpacityProperty, fade);
        _scale.Target = _bubbleScale.Target = 0.5;
        StartShapeLoop();
    }

    static void Safely(Action step)
    {
        try
        {
            step();
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    int _volumePending;

    void OnVolumeChanged()
    {
        if (Interlocked.Exchange(ref _volumePending, 1) != 0) return;
        Dispatcher.InvokeAsync(() =>
        {
            Interlocked.Exchange(ref _volumePending, 0);
            if (_ticker.IsEnabled) Safely(PollVolume);
        });
    }

    void UpdateTickRate()
    {
        bool tracking = _countdown.IsRunning || _obs.Recording || _view == View.Karaoke ||
            (_media.IsPlaying && ((!IsConcealed && (_view is View.Media or View.MediaBig || BubbleMusicShown)) ||
                (Settings.PointerLyric && !Settings.GameMode)));
        var interval = tracking ? TickInterval : IdleTick;
        if (_ticker.Interval != interval) _ticker.Interval = interval;
    }

    void OnTick()
    {
        long now = _clock.ElapsedMilliseconds;
        if (_bassShown.Target > 0) TickBass(now / 1000d);
        if (_discordBass != null) TickDiscordBass(now / 1000d);
        SyncGameProgress();
        if (App.Preview)
        {
            if (now >= _nextClock)
            {
                _nextClock = now + 1000;
                UpdateVoiceTime();
            }
            return;
        }
        UpdateTickRate();
        if (now >= _nextHeadset)
        {
            _nextHeadset = now + 30_000;
            Safely(() => ReadHeadset(_audio.Device));
        }
        if (!IsConcealed) Safely(() => UpdateLyric());
        if (Settings.PointerLyric || _pointerLyric != null) Safely(UpdatePointerLyric);
        if (_activityReader != null) _ = ScanActivitiesAsync();
        if (_countdown.IsRunning) Safely(UpdateTimer);
        if (_obs.Recording) Safely(UpdateRecord);
        if (now >= _nextScreenCheck)
        {
            _nextScreenCheck = now + 500;
            Safely(FollowWindow);
            Safely(CheckFullscreen);
            Safely(PollDoNotDisturb);
        }
        if (now >= _nextClock)
        {
            _nextClock = now + 1000;
            Safely(PollVolume);
            if (_view == View.Mixer) Safely(RefreshMixer);
            Safely(UpdateClock);
            Safely(UpdateVoiceTime);
            Safely(PollPower);
            _ = _weather.RefreshAsync();
            Safely(StayOnTop);
            if (_media.IsPlaying) _lastPlayedAt = DateTime.UtcNow;
            Safely(UpdateView);
        }
    }

    View TargetView()
    {
        View target = _forcedView ?? _panel switch
        {
            Panel.Menu => View.Menu,
            Panel.Mixer => View.Mixer,
            Panel.Settings => View.Settings,
            Panel.Activities => View.Activities,
            Panel.Modes => View.Modes,
            Panel.Look => View.Look,
            Panel.Update => View.Update,
            Panel.Lyrics => View.Lyrics,
            Panel.Discord => View.Discord,
            Panel.DiscordVoice => View.DiscordVoice,
            Panel.DiscordMessages => View.DiscordMessages,
            Panel.Voice => _discord.InCall ? View.VoiceBig : View.IdleBig,
            Panel.Shelf => View.Shelf,
            Panel.Weather => View.Weather,
            Panel.Place => View.Place,
            Panel.Qr => View.Qr,
            Panel.TimerSet => View.TimerSet,
            Panel.Record => _obs.Recording ? View.RecordBig : View.RecordSet,
            Panel.Timer when _countdown.IsActive => View.TimerBig,
            Panel.Karaoke => _media.HasTrack ? View.Karaoke : View.IdleBig,
            Panel.Timer or Panel.Player => MusicOn ? View.MediaBig : ShowsVoice ? View.VoiceBig : View.IdleBig,
            _ => _transientView ?? (_updater.IsUpdating ? View.Loading
                : ShowsVoice ? View.Voice : IsMediaActive ? View.Media : HasActivity ? View.Activity
                : _obs.Recording ? View.Record : _countdown.IsActive ? View.Timer : View.Idle),
        };
        if (!App.Preview && !Settings.DiscordEnabled)
        {
            if (target is View.Voice or View.VoiceBig or View.Message)
                target = IsMediaActive ? View.Media : HasActivity ? View.Activity : _obs.Recording ? View.Record : _countdown.IsActive ? View.Timer : View.Idle;
        }
        return target == View.Toast && !MusicOn ? View.Idle : target;
    }

    void UpdateView()
    {
        View target = TargetView();
        if (target == View.MediaBig && _view != View.MediaBig && !_openingFromMusicDock)
            _musicDockScreen = Rect.Empty;
        if (_view == View.MediaBig && target == View.Voice && ShowsVoice && IsMediaActive &&
            Settings.DiscordMusicBubble && _musicDockMode == Settings.DiscordMusicState && !_musicDockScreen.IsEmpty)
            _returningToMusicDock = true;
        else if (target != View.Voice)
        {
            _returningToMusicDock = false;
            if (target != View.MediaBig) _musicDockScreen = Rect.Empty;
        }
        if (_view == View.MediaBig && HasBottomMusicDestination(target))
        {
            if (!_returningToBottomMusic) BeginReturnToBottomMusic();
            return;
        }
        if (_returningToBottomMusic)
        {
            _returningToBottomMusic = false;
            RestoreVoiceLayer();
            if (target == _view)
            {
                _islandShiftY.Target = 0;
                _fadingInBottomPlayer = true;
                UpdateTargets();
            }
        }
        bool changed = target != _view;
        if (changed)
        {
            if (_view == View.MediaBig && target == View.Voice) _refreshCompanionPointer = true;
            MorphTo(target);
        }

        // музыка начала или перестала играть в звонке: пузырь должен выйти из острова или влиться обратно
        bool musicBubble = WantsMusicBubble();
        if (musicBubble != _musicBubbleWanted)
        {
            _musicBubbleWanted = musicBubble;
            UpdateTargets();
            if (musicBubble && Settings.DiscordMusicState == DiscordMusicState.Normal) UpdateLyric(true);
        }

        SyncEq();
        SyncRim();
        SyncCover();
        SyncCompactAnimation();
        if (!changed) return;
        if (target == View.MediaBig) StartSeekLoop();
        if (target == View.Media) UpdateLyric(true);
    }

    void TuneMorph(bool growing)
    {
        // Keep both axes in phase, including when a transition is reversed mid-flight.
        double stiffness = growing ? 165 : 195;
        double damping = growing ? 21 : 25;
        _width.Tune(stiffness, damping);
        _height.Tune(stiffness, damping);
        _radius.Tune(stiffness, damping);
    }

    void MorphTo(View target)
    {
        EndGrowFromBubble();
        View previous = _view;
        PillShape from = ShapeOf(previous);
        FrameworkElement next = EnsureView(target);
        if (target == View.Mixer) RefreshMixer();
        if (target == View.Modes) ModesPage.Refresh(false);
        _view = target;
        FitPageToDisplay(target, entering: true);
        if (target == View.Activities) ActivitiesPage.Refresh(_activityRows);
        if (target == View.Karaoke) UpdateKaraoke();
        if (target == View.MediaBig) UpdatePlayerLyrics(true);
        else ShowLyricsPlaceholder(false);

        PillShape to = ShapeOf(target);
        if (to.Height < from.Height && _panel != Panel.None)
        {
            _shrinkGraceUntil = _clock.Elapsed.TotalSeconds + 3.0;
            if (!_hovered)
            {
                _collapseTimeout.Start(TimeSpan.FromSeconds(Math.Max(Settings.CollapseDelayTime.TotalSeconds, 3.0)));
            }
        }
        bool growing = to.Width * to.Height >= from.Width * from.Height;
        bool trackCard = previous == View.Toast || target == View.Toast;
        if (trackCard)
        {
            _width.Tune(growing ? 330 : 260, growing ? 22 : 27);
            _height.Tune(growing ? 220 : 400, growing ? 22 : 33);
        }
        else TuneMorph(growing);
        foreach (Spring spring in _spotSprings) spring.Tune(_height.Stiffness, _height.Damping);

        _morphing = true;
        if (_finishingBottomMusicReturn && target == View.Voice)
            SetPlayerLayer(VoiceView, true, 1);
        else if (_openingFromBottomMusic && target == View.MediaBig)
        {
            foreach (FrameworkElement view in _views.Values)
                if (view != MediaBigView && view.IsVisible) SetPlayerLayer(view, false, 0);
            SetPlayerLayer(MediaBigView, true, 0);
        }
        else SwitchView(next, MenuDirection(previous, target), trackCard);
        SwitchBackdrop(target);
        if (!App.Preview)
        {
            if (target == View.Place) BeginTyping();
            else if (previous == View.Place) EndTyping();
        }
        MoveMediaSpot(previous, target, to);
        UpdateTargets();
    }

    void MoveMediaSpot(View from, View to, PillShape size)
    {
        bool had = MediaSpots.ContainsKey(from), has = MediaSpots.TryGetValue(to, out MediaSpot spot);
        if (has)
        {
            bool fresh = IsHidden(Shared);
            double[] places = spot.Values;
            for (int i = 0; i < _spotSprings.Length; i++)
            {
                if (fresh) _spotSprings[i].Snap(places[i]);
                else _spotSprings[i].Target = places[i];
            }
        }
        if (has) Art.ShowRim = to == View.MediaBig;
        ArtSpot.Cursor = to == View.MediaBig ? Cursors.Hand : null;
        if (has == had) return;

        ScaleTransform scale = FadeScaleOf(Shared);
        scale.CenterX = HostWidth / 2;
        scale.CenterY = (has ? size : ShapeOf(from)).Height / 2;
        if (has) FadeIn(Shared);
        else FadeOut(Shared);
    }

    static int MenuDirection(View from, View to) =>
        IsPageOf(from, to) ? 1 : IsPageOf(to, from) ? -1 : 0;

    static bool IsPageOf(View parent, View page) =>
        parent == View.MediaBig && page == View.Karaoke || parent == View.Menu && MenuPages.Contains(page) || parent == View.Settings && SettingsPages.Contains(page)
        || parent == View.Weather && WeatherPages.Contains(page) || parent == View.Discord && DiscordPages.Contains(page);

    PillShape ShapeOf(View view) => view switch
    {
        _ when _pageHeights.ContainsKey(view) => PillShapes[view] with { Height = _views[view].Height },

        View.Voice => PillShapes[view] with { Width = _voiceWidth + (VoiceBassSlot.Visibility == Visibility.Visible ? 75 : 0) },
        View.VoiceBig => PillShapes[view] with { Height = VoiceBigView.Height },
        View.Media => PillShapes[view] with { Width = _compactMediaWidth },
        View.MediaBig when _playerHasLyricRoom => PillShapes[view] with { Height = PlayerHeight + PlayerLyricsHeight },
        View.RecordSet => PillShapes[view] with { Width = RecordSetView.Width },
        View.Update when _views.TryGetValue(view, out var update) => PillShapes[view] with { Height = update.Height },
        View.Activities when _views.TryGetValue(view, out var activities) => PillShapes[view] with { Height = activities.Height },
        View.Weather when _views.TryGetValue(view, out var weather) => PillShapes[view] with { Height = weather.Height },
        View.Mixer when _views.TryGetValue(view, out var mixer) => PillShapes[view] with { Height = mixer.Height },
        View.Place => PillShapes[view] with { Height = PlaceView.Height },
        View.Look when _views.TryGetValue(view, out var look) => PillShapes[view] with { Height = look.Height },
        View.Discord => PillShapes[view] with { Height = DiscordPage.Height },
        _ => PillShapes[view],
    };

    void ShowTransient(View view, double seconds, bool force = false)
    {
        // The alarm owns the notice and its timeout until dismissal. Volume, charge,
        // Discord and other direct callers must not replace either of them.
        if (_ringing && !(force && view == View.Notice)) return;
        if (force) _panel = Panel.None;
        else if (_panel != Panel.None || _hiddenByFullscreen || _sentAway) return;
        _transientView = view;
        _transientTimeout.Start(TimeSpan.FromSeconds(seconds));
        UpdateView();
    }

    void EndTransient()
    {
        _transientView = null;
        SilenceAlarm();
        UpdateView();
    }

    void SelectPanel(Panel panel)
    {
        _panel = panel;
        _transientView = null;
        _transientTimeout.Cancel();
        SilenceAlarm();
    }

    void ShowPanel(Panel panel)
    {
        _panel = panel;
        UpdateView();
    }

    void DismissOutside()
    {
        if (_panel == Panel.None || _pickingFiles || _pickingArea || _dragOver || _draggingOut ||
            _grab != Grab.None || Mouse.Captured != null) return;

        _collapseTimeout.Cancel();
        _shrinkGraceUntil = 0;
        _typedAfter = IntPtr.Zero; // Keep focus on the window the user just clicked.
        _pressed = false;
        EndGrowFromBubble();
        ShowPanel(Panel.None);
    }

    void Collapse()
    {
        if (_hovered || _pickingFiles || IsTyping || _view == View.Karaoke) return;
        if (_clock.Elapsed.TotalSeconds < _shrinkGraceUntil)
        {
            _collapseTimeout.Start(TimeSpan.FromSeconds(_shrinkGraceUntil - _clock.Elapsed.TotalSeconds));
            return;
        }
        EndGrowFromBubble();
        ShowPanel(Panel.None);
    }

    void ApplyShelfTint()
    {
        BubbleShelfIcon.Fill = BubbleShelfText.Foreground = MenuShelf.Foreground = _shelfTint;
    }

    void ReturnFromAway()
    {
        _sentAway = false;
        UpdateTargets();
    }
}
