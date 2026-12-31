using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DynamicIsland;

public partial class MainWindow
{
    const double MinPillSize = 24;
    const double CompactWindowHeight = 96;
    // At 130% the two 34 DIP islands, gap, hover and vertical drag can exceed 160 DIP.
    const double CompanionWindowHeight = 176;
    const double OpenWindowHeight = (HostHeight + 30) * LargestScale / 100.0 + LargestGap;
    double _targetWindowHeight = CompactWindowHeight;
    const double MinScale = 0.01;
    const double ShadowFadeHeight = 50;
    const double OffscreenMargin = 30;
    const double PressedScale = 0.93, PressedOpenScale = 0.975, HoverScale = 1.07;
    const double BubbleGap = 7;
    const double BubbleTuckFactor = 1.6;
    const double BubbleVisibleSplit = 0.01, BubbleClickableSplit = 0.75;
    const double RecordBubbleWidth = 78, TimerBubbleWidth = 78, ShelfBubbleWidth = 54, MusicBubbleWidth = 66, MusicMiniWidth = 34, UpdateBubbleWidth = 36;
    const double BubbleOverlap = 11;
    const double ShelfBubblePadding = 13, ShelfBubblePaddingWithTimer = 10;
    const double MinViewScale = 0.5, MaxViewScale = 1.15;
    const double CacheScaleTolerance = 0.001;
    const double ShadowReach = 100;
    const double PullHandleBottomInset = 6.5;
    const double PullHandleAppearDistance = 10;
    const double PullHandleHiddenWidth = 12, PullHandleMinWidth = 14, PullHandleProgressWidth = 14;
    const double PullHandleReadyWidth = 35, PullHandleOpenWidth = 44, PullHandleOverWidth = 7;
    const double PullHandleHiddenHeight = 2.2, PullHandleMinHeight = 2.4, PullHandleProgressHeight = 0.3;
    const double PullHandleReadyHeight = 3.0, PullHandleOpenHeight = 2.0;
    const double PullHandleHiddenOffsetY = 3.0, PullHandleOverDip = 1.5, PullHandleMaxDriftX = 4;
    const double PullHandleVisibleEpsilon = 0.004;
    static readonly TimeSpan GlassTime = TimeSpan.FromMilliseconds(300);

    readonly Spring _width = new(34), _height = new(34), _radius = new(17);
    readonly Spring _scale = new(1, 320, 20), _offsetY = new(0, 260, 26), _moveX = new(Settings.Position, 300, 30), _trackLean = new(0, 230, 15);
    readonly Spring _userScale = new(Settings.Scale / 100.0, 240, 26), _topGap = new(Settings.Gap, 240, 26);
    readonly Spring _bubbleSplit = new(0), _bubbleScale = new(1, 320, 20);
    readonly Spring _lyricSnapX = new(0, 200, 28), _lyricSnapY = new(0, 200, 28);
    readonly Spring _musicBubbleWidth = new(Settings.DiscordMusicMini ? MusicMiniWidth : MusicBubbleWidth, 260, 24), _bubbleDrag = new(0, 700, 50), _bubbleDragY = new(0, 700, 50);
    readonly Spring _bubbleMusic = new(0, 260, 24), _bubbleRecord = new(0, 260, 24), _bubbleTimer = new(0, 260, 24), _bubbleShelf = new(0, 260, 24), _bubbleUpdate = new(0, 260, 24), _shelfBubbleWidth = new(ShelfBubbleWidth, 260, 24);
    readonly Spring _pullHandleAlpha = new(0, 680, 52), _pullHandleWidth = new(PullHandleHiddenWidth, 500, 38), _pullHandleHeight = new(PullHandleHiddenHeight, 500, 38);
    readonly Spring _pullHandleOffsetY = new(PullHandleHiddenOffsetY, 500, 38), _pullHandleDriftX = new(0, 500, 38);
    readonly FrameLoop _shapeLoop;
    readonly Glass _glass;
    readonly Spring[] _springs;
    Rect _clipRect = Rect.Empty;
    double _bottomClipWidth, _sideClipWidth;
    double _clipRadius;
    bool _morphing, _growing;
    readonly Spring _islandShiftY = new(0, 300, 30);
    bool _returningToBottomMusic, _openingFromBottomMusic, _fadingInBottomPlayer;
    double _musicReturnWidth = CompactMediaWidth;
    bool _finishingBottomMusicReturn, _refreshCompanionPointer;
    bool _returningToMusicDock, _openingFromMusicDock, _musicDockPressed;
    Rect _musicDockScreen = Rect.Empty, _returnVoiceRim = Rect.Empty;
    DiscordMusicState _musicDockMode;
    bool ReturningToSideMusic => _returningToMusicDock && _musicDockMode != DiscordMusicState.Normal &&
        _musicDockMode == Settings.DiscordMusicState && _view == View.Voice;
    double _growBubbleX;
    Rect _pillRect = Rect.Empty, _bubbleRect = Rect.Empty, _growFrom = Rect.Empty;
    readonly List<(int L, int T, int R, int B, int Rad)> _pieces = new(5);
    (int L, int T, int R, int B, int Rad)[] _region = [];
    readonly List<Native.EarRegion> _earPieces = new(8);
    readonly List<Native.EarRegion> _voiceEarPieces = new(2), _previousVoiceEarPieces = new(2);
    Native.EarRegion[] _earRegion = [];
    readonly Spring _bubbleGrow = new(0, 300, 24), _islandShift = new(0, 300, 24), _normalTransition = new(Settings.DiscordMusicState == DiscordMusicState.Normal ? 1 : 0, 240, 24), _bottomMusicScale = new(1, 320, 20), _bottomMusicWidth = new(CompactMediaWidth, 280, 28);
    bool _bottomMusicHovered, _bottomMusicPressed;
    Rect _bottomMusicRect = Rect.Empty;
    bool _pullHandleActive, _pullHandleWasReady, _pullHandleOpened;

    void UpdateTargets()
    {
        FitPageToDisplay(_view);
        PillShape shape = ShapeOf(_view);
        bool compact = shape.Height < CompactMaxHeight;
        double pull = RubberBand(_pull, MaxPull);
        bool dragging = _grab is Grab.Pull or Grab.Move or Grab.TrackLean;
        double lean = Math.Sign(_trackLeanDrag) * RubberBand(Math.Abs(_trackLeanDrag), MaxTrackLean);
        _trackLean.Target = lean;
        _width.Target = shape.Width + pull * PullWidening + Math.Abs(lean) * TrackLeanStretch;
        _height.Target = shape.Height + pull;
        _radius.Target = shape.Radius + pull * PullRounding;
        if (_returningToBottomMusic)
        {
            _width.Target = _musicReturnWidth;
            _height.Target = 34;
            _radius.Target = 17;
        }
        if (MediaSpots.TryGetValue(_view, out MediaSpot spot))
        {
            _coverTop.Target = spot.CoverTop + pull / 2;
            _barsCenterY.Target = spot.BarsCenterY + pull / 2;
            AimCoverAtWholePixels(spot, shape.Width);
        }
        if (dragging) TuneDragSprings(true);
        UpdateBubbleTargets(compact);
        // Grow before the transition starts. Shrink only after the spring and dock return settle.
        _targetWindowHeight = !compact || _grab == Grab.Pull
            ? OpenWindowHeight : BubbleMusicShown ? CompanionWindowHeight : CompactWindowHeight;
        if (Height < _targetWindowHeight) Height = _targetWindowHeight;
        UpdatePullHandleTargets();
        UpdateEdge();
        SyncEq();
        double below = _normalTransition.Target > 0 || _returningToBottomMusic ? BubbleGap + BottomMusic.Height : 0;
        _offsetY.Target = IsConcealed
            ? -(shape.Height + below + OffscreenMargin + _topGap.Target / Math.Max(_userScale.Target, MinScale)) : 0;
        _scale.Target = dragging ? 1 : _pressed ? (compact ? PressedScale : PressedOpenScale) : _hovered && compact ? HoverScale : 1;
        _bubbleScale.Target = _bubblePressed ? PressedScale : _bubbleHovered ? HoverScale : 1;
        _bottomMusicScale.Target = _bottomMusicPressed ? PressedScale : _bottomMusicHovered ? HoverScale : 1;
        StartShapeLoop();
    }

    void UpdatePullHandleTargets()
    {
        bool pulling = _grab == Grab.Pull && _pull > DragThreshold;
        bool ready = pulling && _pull >= PullToOpen;

        if (pulling)
        {
            if (!_pullHandleActive)
            {
                _pullHandleOpened = false;
                if (_pullHandleAlpha.Value < BarelyVisible)
                {
                    _pullHandleWidth.Snap(PullHandleHiddenWidth);
                    _pullHandleHeight.Snap(PullHandleHiddenHeight);
                    _pullHandleOffsetY.Snap(PullHandleHiddenOffsetY);
                    _pullHandleDriftX.Snap(0);
                }
                _pullHandleAlpha.Tune(680, 52);
                _pullHandleWidth.Tune(500, 38);
                _pullHandleHeight.Tune(500, 38);
                _pullHandleOffsetY.Tune(500, 38);
                _pullHandleDriftX.Tune(500, 38);
            }

            if (ready != _pullHandleWasReady)
            {
                if (ready)
                {
                    _pullHandleWidth.Tune(440, 27);
                    _pullHandleHeight.Tune(440, 30);
                    _pullHandleOffsetY.Tune(440, 28);
                    _pullHandleAlpha.Tune(680, 52);
                    _pullHandleWidth.Velocity += 55;
                    _pullHandleOffsetY.Velocity += 18;
                }
                else
                {
                    _pullHandleWidth.Tune(420, 35);
                    _pullHandleHeight.Tune(420, 35);
                    _pullHandleOffsetY.Tune(420, 35);
                    _pullHandleAlpha.Tune(560, 47);
                }
            }

            double raw = _pull - DragThreshold;
            double progress = Math.Clamp(raw / (PullToOpen - DragThreshold), 0, 1);
            double appear = Math.Clamp(raw / PullHandleAppearDistance, 0, 1);
            double eased = 1 - (1 - progress) * (1 - progress);

            if (ready)
            {
                double over = Math.Max(_pull - PullToOpen, 0);
                _pullHandleAlpha.Target = 0.78;
                _pullHandleWidth.Target = PullHandleReadyWidth + RubberBand(over, PullHandleOverWidth);
                _pullHandleHeight.Target = PullHandleReadyHeight;
                _pullHandleOffsetY.Target = RubberBand(over, PullHandleOverDip);
            }
            else
            {
                _pullHandleAlpha.Target = appear * (0.14 + 0.24 * progress);
                _pullHandleWidth.Target = PullHandleMinWidth + PullHandleProgressWidth * eased;
                _pullHandleHeight.Target = PullHandleMinHeight + PullHandleProgressHeight * progress;
                _pullHandleOffsetY.Target = PullHandleHiddenOffsetY * (1 - appear);
            }
            _pullHandleDriftX.Target = Math.Sign(_pullDriftX) * RubberBand(Math.Abs(_pullDriftX), PullHandleMaxDriftX);
        }
        else if (_pullHandleActive || _pullHandleOpened)
        {
            if (_pullHandleOpened)
            {
                _pullHandleAlpha.Tune(980, 62);
                _pullHandleWidth.Tune(440, 36);
                _pullHandleHeight.Tune(480, 38);
                _pullHandleOffsetY.Tune(440, 36);
                _pullHandleDriftX.Tune(420, 34);
                _pullHandleWidth.Target = PullHandleOpenWidth;
                _pullHandleHeight.Target = PullHandleOpenHeight;
                _pullHandleOffsetY.Target = PullHandleHiddenOffsetY;
            }
            else
            {
                _pullHandleAlpha.Tune(460, 42);
                _pullHandleWidth.Tune(385, 35);
                _pullHandleHeight.Tune(385, 35);
                _pullHandleOffsetY.Tune(385, 35);
                _pullHandleDriftX.Tune(360, 32);
                _pullHandleWidth.Target = PullHandleHiddenWidth;
                _pullHandleHeight.Target = PullHandleHiddenHeight;
                _pullHandleOffsetY.Target = PullHandleHiddenOffsetY;
            }
            _pullHandleAlpha.Target = 0;
            _pullHandleDriftX.Target = 0;
        }

        _pullHandleActive = pulling;
        _pullHandleWasReady = ready;
    }

    void UpdateBubbleTargets(bool compact)
    {
        bool music = WantsMusicBubble();
        bool record = _obs.Recording && _view != View.Record;
        bool timer = _countdown.IsActive && _view != View.Timer, shelf = _shelf.Items.Count > 0;
        bool update = _updater.State == Updater.Stage.Available;

        bool isNormal = Settings.DiscordMusicState == DiscordMusicState.Normal && music;
        _normalTransition.Target = isNormal ? 1 : 0;
        if (!isNormal && !_returningToBottomMusic) _bottomMusicWidth.Target = CompactMediaWidth;

        // В верхнем пузыре музыка видна только когда она НЕ в нормальном (нижнем) режиме!
        bool bubbleHasMusic = music && !isNormal;
        bool split = compact && (bubbleHasMusic || record || timer || shelf || update);

        double targetMusicWidth = Settings.DiscordMusicMini ? MusicMiniWidth :
            PausedMusicFace && bubbleHasMusic ? CompactMediaWidth :
            HasCompanionBass && !MusicEarsWithoutFace ? SideMusicBassWidth : MusicBubbleWidth;


        _musicBubbleWidth.Target = targetMusicWidth;
        _bubbleSplit.Target = split ? 1 : 0;
        if (split && bubbleHasMusic && ReturningToSideMusic)
        {
            // The side player reappears in its compact position while the large card shrinks.
            _bubbleSplit.Snap(1);
            _bubbleMusic.Snap(1);
            _musicBubbleWidth.Snap(targetMusicWidth);
        }
        if (compact) _bubbleSplit.Tune(140, 17);
        else _bubbleSplit.Tune(300, 30);
        if (!split && !isNormal) return;

        _bubbleMusic.Target = bubbleHasMusic ? 1 : 0;
        _bubbleRecord.Target = record ? 1 : 0;
        _bubbleTimer.Target = timer ? 1 : 0;
        _bubbleShelf.Target = shelf ? 1 : 0;
        _bubbleUpdate.Target = update ? 1 : 0;
        if (shelf) _shelfBubbleWidth.Target = MeasureShelfBubble();
        if (_bubbleSplit.Value >= BarelyVisible) return;

        _musicBubbleWidth.Snap(_musicBubbleWidth.Target);
        _bubbleMusic.Snap(_bubbleMusic.Target);
        _bubbleRecord.Snap(_bubbleRecord.Target);
        _bubbleTimer.Snap(_bubbleTimer.Target);
        _bubbleShelf.Snap(_bubbleShelf.Target);
        _bubbleUpdate.Snap(_bubbleUpdate.Target);
        _shelfBubbleWidth.Snap(_shelfBubbleWidth.Target);
        _normalTransition.Snap(_normalTransition.Target);
    }

    static double RubberBand(double distance, double limit) => limit * (1 - 1 / (distance * DragFollow / limit + 1));

    void TuneDragSprings(bool tight)
    {
        (double stiffness, double damping) = tight ? (900.0, 60.0) : (300.0, 21.0);
        _width.Tune(stiffness, damping);
        _height.Tune(stiffness, damping);
        foreach (Spring spring in _spotSprings) spring.Tune(stiffness, damping);
        _radius.Tune(tight ? 900 : 300, tight ? 60 : 30);
        _moveX.Tune(tight ? 900 : 300, tight ? 60 : 30);
        _trackLean.Tune(tight ? 900 : 230, tight ? 60 : 15);
        _bubbleDragY.Tune(tight ? 900 : 300, tight ? 60 : 30);
    }

    /// <summary>
    /// Как далеко остров может уехать от центра экрана налево и направо, чтобы пилюля и пузырь справа от неё остались на экране.
    /// </summary>
    (double Left, double Right) MoveRange(double pillWidth, double bubbleSplit)
    {
        double size = Math.Max(_userScale.Value, MinScale);
        double available = _display is { } display ? display.Bounds.Width / display.Scale : SystemParameters.PrimaryScreenWidth;
        double reach = available / 2 - ScreenEdgeMargin - pillWidth * size / 2;
        double bubble = (BubbleGap + Bubble.Width) * size * Math.Clamp(bubbleSplit, 0, 1);
        return (Math.Max(reach, 0), Math.Max(reach - bubble, 0));
    }

    void PlaceWindow(double pillWidth)
    {
        (double left, double right) = MoveRange(pillWidth, _bubbleSplit.Value);
        double move = Math.Clamp(_moveX.Value, -left, right);
        if (_display is { } display)
        {
            if (Native.PlaceOnDisplay(_hwnd, display, Width, move) && _glass.IsOn) _glass.Place();
            return;
        }

        double at = Math.Round((SystemParameters.PrimaryScreenWidth - Width) / 2 + move);
        if (at == Left && Top == 0) return;
        Left = at;
        Top = 0;
        if (_glass.IsOn) _glass.Place();
    }

    double MeasureShelfBubble()
    {
        BubbleShelf.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Max(ShelfBubbleWidth, BubbleShelf.DesiredSize.Width - BubbleShelf.Margin.Right + 2 * ShelfBubblePadding);
    }

    void StartShapeLoop() => _shapeLoop.Start();

    bool AdvanceShape(double dt)
    {
        // Avoid skipping most of a transition after a late frame or a layout stall.
        if (_morphing && _grab == Grab.None && FrameLoop.ModeMinimum == 0) dt = Math.Min(dt, 1.0 / 40);
        bool moving = false;
        foreach (Spring spring in _springs) moving |= spring.Advance(dt);
        if (_returningToBottomMusic && NearMusicDock(_width) && NearMusicDock(_height) &&
            NearMusicDock(_radius) && NearMusicDock(_islandShift) && NearMusicDock(_islandShiftY))
        {
            FinishReturnToBottomMusic();
            ApplyShape();
            return true;
        }
        if (!moving)
        {
            EndMorph();
            EndGrowFromBubble();
        }
        // The edge handle moves independently of the island, up to 124 DIP plus its own height.
        // Its spring can be stationary while held. Keep the extra room until the return settles.
        double requiredHeight = _edgePull.Target > 0 ? Math.Max(CompanionWindowHeight, _targetWindowHeight) : _targetWindowHeight;
        if (Height < requiredHeight || (!moving && Height > requiredHeight)) Height = requiredHeight;
        ApplyShape();
        return moving || IsLyricSettling || BassAnimating;
    }

    void ApplyShape()
    {
        double w = Math.Max(_width.Value, MinPillSize), h = Math.Max(_height.Value, MinPillSize);
        double r = Math.Clamp(_radius.Value, 0, Math.Min(w, h) / 2);
        var pill = new Rect((HostWidth - w) / 2, 0, w, h);
        double scale = Math.Max(_scale.Value, MinScale), size = Math.Max(_userScale.Value, MinScale);
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleY;

        _pillRect = pill;
        IslandShift.X = _islandShift.Value;
        IslandShift.Y = _islandShiftY.Value;
        Pill.Width = w;
        Pill.Height = h;
        Pill.CornerRadius = new CornerRadius(r);
        Canvas.SetLeft(BackdropBox, pill.Left);
        BackdropBox.Width = w;
        BackdropBox.Height = h;
        Shadow.Opacity = 0.34 + 0.66 * Math.Clamp((h - CompactMaxHeight) / ShadowFadeHeight, 0, 1);
        CompactGlow.Width = w;
        CompactGlow.Height = Math.Min(h, 34);
        CompactGlow.Margin = new Thickness(0, h - CompactGlow.Height, 0, 0);

        FitMediaViews(w, h);
        if (_morphing) FitViews(w, h);
        if (_fadingInBottomPlayer || _returningToBottomMusic)
        {
            double opacity = PlayerLayerOpacity(h);
            MediaBigView.Opacity = Shared.Opacity = opacity;
            MediaBigView.IsHitTestVisible = Shared.IsHitTestVisible = opacity > 0.9 && !_returningToBottomMusic;
        }
        ApplyShelfScroll();
        ApplyLookScroll();
        ApplyUpdateNotesScroll();
        StretchVolumeBar();

        IslandScale.ScaleX = IslandScale.ScaleY = scale;
        RootSize.ScaleX = RootSize.ScaleY = size;
        double topGap = _topGap.Value / size;
        if ((Settings.MusicBassEarsOnly || PausedMusicFace) && ShowingMusicBass)
        {
            // The lower companion has this space naturally. The solo pill is next to the screen edge.
            double earVisibility = Math.Clamp((54 - h) / 20, 0, 1);
            double earGap = EarGap(FullEarHeadroom, PausedMusicFace || Settings.MusicSmallEars) * scale + EarScreenInset / size;
            topGap += Math.Max(0, earGap - topGap) * earVisibility;
        }
        else if (Settings.DiscordBassEarsOnly && HasVoiceBass)
            topGap = Math.Max(topGap, DiscordEarHeadroom * scale + EarScreenInset / size);
        RootMove.Y = _offsetY.Value + topGap;
        // EdgeZone is a sibling of Root and remains available after the island leaves the screen.
        Root.Visibility = IsConcealed && _offsetY.Value == _offsetY.Target ? Visibility.Hidden : Visibility.Visible;
        PlaceWindow(w);
        RootTrackLean.X = 0;
        if (Math.Abs(_trackLean.Value) > .01)
            RootTrackLean.X = KeepDockOnDisplay(pill, new Vector(_trackLean.Value, 0)).X;
        SharpenLyricCache(dpi);

        PlaceCoverAndBars(pill);
        PlaceBubble(pill, r, scale);
        PlaceRimBass(pill);
        SyncDiscordEarOverlay();
        PlaceGestureHints(pill);
        PlaceEdge();

        Geometry? outer = Body.OuterGeometry;
        if (pill != _clipRect || r != _clipRadius || !ReferenceEquals(Shadow.Data, outer))
        {
            _clipRect = pill;
            _clipRadius = r;
            Geometry pillOutline = Squircle.Of(pill, r);
            (Rect inside, double insideRadius) = Body.PillInside;
            Geometry insideClip = inside.IsEmpty ? pillOutline : Squircle.Of(inside, insideRadius);
            Host.Clip = Shared.Clip = pillOutline;
            Backdrops.Clip = GestureHints.Clip = insideClip;
            Shadow.Data = outer ?? pillOutline;
            Shadow.Clip = _glass.IsOn ? Around(Shadow.Data) : null;
        }
        CutGlass(dpi);
        UpdateWindowRegion(dpi);
        if (_returningToMusicDock && !_returningToBottomMusic && !_morphing)
        {
            _returningToMusicDock = false;
            _refreshCompanionPointer = _view == View.Voice;
        }
        if (_refreshCompanionPointer && _view == View.Voice && WantsMusicBubble() &&
            (BottomMusic.IsVisible && BottomMusicReady || Bubble.IsVisible && SideBubbleReady && BubbleMusic.Opacity > .5))
        {
            _refreshCompanionPointer = false;
            Dispatcher.InvokeAsync(RefreshCompanionPointer, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    void RefreshCompanionPointer()
    {
        if (!Root.IsHitTestVisible || _panel != Panel.None || _view != View.Voice || System.Windows.Input.Mouse.Captured != null) return;
        System.Windows.Input.Mouse.Synchronize();
        var cursor = Native.CursorPosition;
        SyncCompanionPointerAt(PointFromScreen(new Point(cursor.X, cursor.Y)));
    }

    void SyncCompanionPointerAt(Point point)
    {
        var companion = MusicCompanionAt(point, allowHoverFootprint: true);
        bool bottom = companion == BottomMusic, side = companion == Bubble || (companion == null && Bubble.IsMouseOver);
        if (bottom == _bottomMusicHovered && side == _bubbleHovered && (companion == null || !_hovered)) return;
        _bottomMusicHovered = bottom;
        _bubbleHovered = side;
        if (companion != null)
        {
            _hovered = false;
            var at = TransformToDescendant(companion).Transform(point);
            TrackCompanionBassPointer(bottom, at.X);
        }
        UpdateTargets();
    }

    FrameworkElement? MusicCompanionAt(Point point, bool allowHoverFootprint)
    {
        if (_panel != Panel.None || _view != View.Voice || _returningToBottomMusic || !WantsMusicBubble()) return null;

        bool Contains(FrameworkElement element)
        {
            if (!element.IsVisible || !(element == BottomMusic ? BottomMusicReady : SideBubbleReady)) return false;
            var at = element.TransformToAncestor(this).TransformBounds(new Rect(0, 0, element.Width, element.Height));
            if (allowHoverFootprint)
            {
                double current = element == BottomMusic ? BottomMusicScale.ScaleX : BubbleScale.ScaleX;
                if (current > MinScale && current < HoverScale)
                    at = new Rect(at.TopLeft, new Size(at.Width * HoverScale / current, at.Height * HoverScale / current));
            }
            return at.Contains(point);
        }

        if (Contains(BottomMusic)) return BottomMusic;
        if (!Contains(Bubble)) return null;
        return BubblePanelAt(TransformToDescendant(Bubble).Transform(point).X) == Panel.Player ? Bubble : null;
    }

    bool MusicDockContains(Point point) => _panel == Panel.None && ShowsVoice && IsMediaActive &&
        Settings.DiscordMusicBubble && _musicDockMode == Settings.DiscordMusicState && _musicDockScreen.Contains(PointToScreen(point));

    bool AtReturningMusicDock(Point point) => _returningToMusicDock && MusicDockContains(point);

    bool TryOpenMusicCompanionAt(Point point)
    {
        if (AtReturningMusicDock(point))
        {
            OpenCompanionPlayer(_musicDockMode == DiscordMusicState.Normal);
            return true;
        }
        if (MusicCompanionAt(point, allowHoverFootprint: false) is not { } target) return false;
        OpenCompanionPlayer(target == BottomMusic);
        return true;
    }

    static double PlayerLayerOpacity(double height)
    {
        double progress = Math.Clamp((height - 68) / 80, 0, 1);
        return progress * progress * (3 - 2 * progress);
    }

    const int RegionMarginDip = 2;

    void RegionPiece(FrameworkElement el, double radius, List<(int L, int T, int R, int B, int Rad)> pieces, double dpi)
    {
        if (el.RenderSize.Width < 1 || el.RenderSize.Height < 1) return;
        AddRegion(el, new Rect(el.RenderSize), radius, pieces, dpi);
    }

    void AddRegion(FrameworkElement el, Rect bounds, double radius, List<(int L, int T, int R, int B, int Rad)> pieces, double dpi)
    {
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return;
        Rect at = el.TransformToAncestor(this).TransformBounds(bounds);
        if (at.IsEmpty) return;
        double scaleX = at.Width / bounds.Width;
        int margin = (int)Math.Round(RegionMarginDip * dpi);
        pieces.Add((
            (int)Math.Floor(at.Left * dpi) - margin,
            (int)Math.Floor(at.Top * dpi) - margin,
            (int)Math.Ceiling(at.Right * dpi) + margin,
            (int)Math.Ceiling(at.Bottom * dpi) + margin,
            (int)Math.Round(radius * scaleX * dpi) + margin));
    }

    void AddIslandRegions(double dpi)
    {
        var pieces = _pieces;
        // Rendering runs before WPF arranges the new Border.Width/Height.
        // Clip the HWND to the same geometry the body will draw this frame.
        AddRegion(Island, _pillRect, Pill.CornerRadius.TopLeft, pieces, dpi);

        if (Bubble.IsVisible) RegionPiece(Bubble, Bubble.RenderSize.Height / 2, pieces, dpi);
        if (BottomMusic.IsVisible) RegionPiece(BottomMusic, BottomMusic.RenderSize.Height / 2, pieces, dpi);
        if (PullHandle.IsVisible) RegionPiece(PullHandle, PullHandle.RenderSize.Height / 2, pieces, dpi);
        if (ReturnVoiceLayer.IsVisible) RegionPiece(ReturnVoiceLayer, ReturnVoiceLayer.RenderSize.Height / 2, pieces, dpi);
        _idleBass?.AppendEarRegions(this, dpi, _earPieces);
        _musicBass?.AppendEarRegions(this, dpi, _earPieces);
        _voiceEarPieces.Clear();
        if (_discordBass is { ExternalEars: false } voiceBass)
            voiceBass.AppendEarRegions(this, dpi, _voiceEarPieces);
        _earPieces.AddRange(_voiceEarPieces);
        if (_morphing && _voiceEarPieces.Count != 0 && _view is View.Voice or View.VoiceBig)
        {
            // The native clip can advance before the layered WPF surface presents this frame.
            // Retain only the preceding ear silhouettes, never the gap between them.
            foreach (var polygon in _previousVoiceEarPieces)
                if (!_voiceEarPieces.Contains(polygon)) _earPieces.Add(polygon);
        }
        _previousVoiceEarPieces.Clear();
        _previousVoiceEarPieces.AddRange(_voiceEarPieces);
        _sideMusicBass?.AppendEarRegions(this, dpi, _earPieces);
        _bottomMusicBass?.AppendEarRegions(this, dpi, _earPieces);
    }

    void UpdateWindowRegion(double dpi)
    {
        if (_hwnd == IntPtr.Zero) return;
        _pieces.Clear();
        _earPieces.Clear();
        if (Root.Visibility == Visibility.Visible) AddIslandRegions(dpi);
        else _previousVoiceEarPieces.Clear();
        if (EdgeZone.IsVisible) RegionPiece(EdgeZone, 6, _pieces, dpi);
        var next = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_pieces);
        var ears = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_earPieces);
        if (next.SequenceEqual(_region) && ears.SequenceEqual(_earRegion)) return;
        if (Native.SetShapeRegion(_hwnd, next, ears))
        {
            if (_region.Length != next.Length) _region = next.ToArray();
            else next.CopyTo(_region);
            if (_earRegion.Length != ears.Length) _earRegion = ears.ToArray();
            else ears.CopyTo(_earRegion);
        }
    }

    void PlaceGestureHints(Rect pill)
    {
        double handleAlpha = Math.Clamp(_pullHandleAlpha.Value, 0, 1);
        bool showHandle = handleAlpha > PullHandleVisibleEpsilon;
        PullHandle.SetVisible(showHandle);
        if (showHandle)
        {
            double handleW = Math.Clamp(_pullHandleWidth.Value, 2, Math.Max(pill.Width - 16, 2));
            double handleH = Math.Clamp(_pullHandleHeight.Value, 1, 6);
            double centerX = pill.Left + pill.Width / 2 + _pullHandleDriftX.Value;
            double centerY = pill.Bottom - PullHandleBottomInset + _pullHandleOffsetY.Value;

            PullHandle.Opacity = handleAlpha;
            PullHandle.Width = handleW;
            PullHandle.Height = handleH;
            PullHandle.CornerRadius = new CornerRadius(handleH / 2);
            PullHandleMove.X = centerX - handleW / 2;
            PullHandleMove.Y = centerY - handleH / 2;
        }
        else if (_pullHandleAlpha.Target <= 0)
        {
            _pullHandleOpened = false;
        }
    }

    void SharpenLyricCache(double dpi)
    {
        double sharp = Math.Max(_userScale.Target, MinScale) * dpi;
        if (Math.Abs(_lyricCache.RenderAtScale - sharp) > CacheScaleTolerance) _lyricCache.RenderAtScale = sharp;
        AimLyricAtWholePixels(dpi);
    }

    bool IsLyricSettling => _lyricSnapX.Value != _lyricSnapX.Target || _lyricSnapY.Value != _lyricSnapY.Target;

    void AimLyricAtWholePixels(double dpi)
    {
        if (_view == View.Media && LyricBox.IsVisible && Root.TransformToAncestor(this) is Transform place)
        {
            Point inIsland = LyricBox.TranslatePoint(new Point(-LyricSnap.X, -LyricSnap.Y), Island);
            Matrix toWindow = place.Value;
            Point unscaled = toWindow.Transform(inIsland + VisualTreeHelper.GetOffset(Island));
            double pixelsPerUnit = Math.Max(toWindow.M11, MinScale) * dpi;
            _lyricSnapX.Target = (Math.Round(unscaled.X * dpi) - unscaled.X * dpi) / pixelsPerUnit;
            _lyricSnapY.Target = (Math.Round(unscaled.Y * dpi) - unscaled.Y * dpi) / pixelsPerUnit;
        }
        LyricSnap.X = _lyricSnapX.Value;
        LyricSnap.Y = _lyricSnapY.Value;
    }

    static Geometry Around(Geometry hole)
    {
        var around = new GeometryGroup { FillRule = FillRule.EvenOdd };
        around.Children.Add(new RectangleGeometry(new Rect(-ShadowReach, -ShadowReach, HostWidth + 2 * ShadowReach, HostHeight + 2 * ShadowReach)));
        around.Children.Add(hole);
        return around;
    }

    void CutGlass(double dpi)
    {
        if (!_glass.IsOn || Body.TransformToAncestor(this) is not Transform place) return;
        Matrix toPixels = place.Value;
        toPixels.Scale(dpi, dpi);
        // Compositor clips track the springs. Restore the exact bevel once settled.
        bool movingPills = _morphing && Body.BubbleInside.Box.IsEmpty;
        _glass.Cut(Body.InnerGeometry, Body.BevelRingGeometry, Body.PillInside, Body.BubbleInside, Body.ExtraInside, toPixels, movingPills);
    }

    void SyncGlass(bool animate)
    {
        if (Settings.Glass && !Settings.GameMode)
        {
            _glass.Show();
            Reshape();
        }
        Body.Thin(Settings.Glass && !Settings.GameMode, animate ? GlassTime : TimeSpan.Zero, HideGlassOnceCovered);
    }

    void HideGlassOnceCovered()
    {
        if ((Settings.Glass && !Settings.GameMode) || !_glass.IsOn) return;
        _glass.Hide();
        Reshape();
    }

    void Reshape()
    {
        _clipRect = Rect.Empty;
        ApplyShape();
    }

    bool SideBubbleReady => _bubbleSplit.Value > BubbleClickableSplit && !_growing;
    bool BottomMusicReady => !_returningToBottomMusic && !_fadingInBottomPlayer && _normalTransition.Value > .7 && !_growing;

    void PlaceBubble(Rect pill, double r, double scale)
    {
        double split = _bubbleSplit.Value, bubble = Math.Max(_bubbleScale.Value, MinScale);
        double music = Math.Max(_bubbleMusic.Value, 0), record = Math.Max(_bubbleRecord.Value, 0);
        double timer = Math.Max(_bubbleTimer.Value, 0), shelf = Math.Max(_bubbleShelf.Value, 0);
        double update = Math.Max(_bubbleUpdate.Value, 0);

        double musicWidth = _musicBubbleWidth.Value;
        double[] weights = [music, record, timer, shelf, update];
        double[] widths = [musicWidth, RecordBubbleWidth, TimerBubbleWidth, _shelfBubbleWidth.Value, UpdateBubbleWidth];
        double total = 0, seams = 0;
        for (int i = 0; i < weights.Length; i++)
        {
            total += widths[i] * weights[i];
            for (int j = i + 1; j < weights.Length; j++)
            {
                double between = 1;
                for (int k = i + 1; k < j; k++) between *= 1 - Math.Clamp(weights[k], 0, 1);
                seams += weights[i] * weights[j] * between;
            }
        }
        double wide = Math.Max(total - BubbleOverlap * seams, Bubble.Height);
        bool apart = split > BubbleVisibleSplit && (music > 0 || record > 0 || timer > 0 || shelf > 0 || update > 0);
        Bubble.SetVisible(apart);
        Bubble.Width = wide;
        if (apart && wide != _sideClipWidth)
        {
            _sideClipWidth = wide;
            BubbleBody.Clip = Squircle.Of(new Rect(0, 0, wide, Bubble.Height), Bubble.Height / 2);
        }
        BubbleMusic.Opacity = Math.Clamp(music * 2 - 1, 0, 1);
        BubbleMusic.Width = musicWidth;
        BubbleGlow.Width = wide;
        BubbleGlow.Height = Bubble.Height;

        bool pauseTitle = PausedMusicFace && musicWidth > 150 && !Settings.DiscordMusicMini;
        BubbleMusicInfo.SetVisible(pauseTitle);
        if (pauseTitle)
        {
            BubbleMusicInfo.Margin = new Thickness(36, 0, 79, 0);
            BubbleMusicTitle.Opacity = .8;
            BubbleMusicArtist.SetVisible(false);
        }
        double open = Math.Clamp((musicWidth - MusicMiniWidth) / (MusicBubbleWidth - MusicMiniWidth), 0, 1);
        BubbleCoverBox.Margin = new Thickness(6 + 2 * open, 0, 0, 0);
        BubbleEq.Opacity = Math.Clamp(open * 2 - 1, 0, 1);

        BubbleRecord.Opacity = Math.Clamp(record * 2 - 1, 0, 1);
        BubbleTimer.Opacity = Math.Clamp(timer * 2 - 1, 0, 1);
        double afterMusic = (musicWidth - BubbleOverlap) * music;
        BubbleRecord.Margin = new Thickness(afterMusic, 0, 0, 0);
        BubbleTimer.Margin = new Thickness(afterMusic + (RecordBubbleWidth - BubbleOverlap) * record, 0, 0, 0);
        BubbleShelf.Opacity = Math.Clamp(shelf * 2 - 1, 0, 1);
        BubbleShelf.Margin = new Thickness(0, 0, ShelfBubblePadding + (ShelfBubblePaddingWithTimer - ShelfBubblePadding) * Math.Clamp(Math.Max(timer, record), 0, 1), 0);
        BubbleUpdate.Opacity = Math.Clamp(update * 2 - 1, 0, 1);
        BubbleUpdate.SetVisible(update > 0.05);
        double afterItems = afterMusic + (RecordBubbleWidth - BubbleOverlap) * record + (TimerBubbleWidth - BubbleOverlap) * timer + (_shelfBubbleWidth.Value - BubbleOverlap) * shelf;
        BubbleUpdate.Margin = new Thickness(afterItems, 0, 0, 0);

        BubbleScale.ScaleX = BubbleScale.ScaleY = bubble;
        BubbleBody.Opacity = _growing ? Math.Clamp(1 - _bubbleGrow.Value * 4, 0, 1) : Math.Clamp(split * 4 - 3, 0, 1);
        Bubble.IsHitTestVisible = SideBubbleReady;

        // Верхний пузырь ВСЕГДА позиционируется сбоку от основного острова
        double tuck = Math.Max(r - Bubble.Height / 2, 0) * BubbleTuckFactor * (1 - Math.Clamp(split, 0, 1)) * scale;
        double anchorWidth = ReturningToSideMusic ? ShapeOf(View.Voice).Width : pill.Width;
        double bubbleLeft = _growing ? _growBubbleX : (anchorWidth * scale - wide) / 2 + (BubbleGap + wide) * split - tuck;
        Vector sideSlide = apart && !_growing
            ? KeepDockOnDisplay(new Rect((HostWidth - wide) / 2 + bubbleLeft, 0, wide * bubble, Bubble.Height * bubble),
                _dockDragBottom ? default : new Vector(_bubbleDrag.Value, _bubbleDragY.Value), fit: true)
            : default;
        BubbleMove.X = bubbleLeft + sideSlide.X;
        BubbleMove.Y = sideSlide.Y;
        double past = ((BubbleGap + wide) * split - wide - tuck + sideSlide.X) / scale;
        Rect shape = apart ? new Rect((HostWidth + anchorWidth) / 2 + past, sideSlide.Y / scale,
            wide * bubble / scale, Bubble.Height * bubble / scale) : Rect.Empty;

        if (_growing && _bottomMusicRect.IsEmpty) shape = SwallowedPill(pill, scale);
        else _bubbleRect = shape;

        // Нижний остров музыки (нормальный режим под Дискордом)
        double normProg = Math.Clamp(_normalTransition.Value, 0, 1);
        Rect bottomShape = Rect.Empty;
        bool morphingBottom = _returningToBottomMusic || _fadingInBottomPlayer;
        if (morphingBottom || (normProg > 0.01 && WantsMusicBubble()))
        {
            BottomMusic.SetVisible(true);
            double bottomScale = Math.Max(morphingBottom ? scale : _bottomMusicScale.Value, MinScale);
            BottomMusicScale.ScaleX = BottomMusicScale.ScaleY = bottomScale;
            double normWidth = morphingBottom ? _musicReturnWidth : Math.Max(_bottomMusicWidth.Value, CompactMediaWidth);
            BottomMusic.Width = normWidth;
            CentreNormalLyrics();
            if (normWidth != _bottomClipWidth)
            {
                _bottomClipWidth = normWidth;
                NormalMusicContent.Width = normWidth;
                double normBox = Math.Max(normWidth - NormalLyricInset, 2 * LyricFadeEdge);
                NormalLyricMask.EndPoint = new Point(normBox, 0);
                NormalLyricMaskIn.Offset = LyricFadeEdge / normBox;
                NormalLyricMaskOut.Offset = 1 - LyricFadeEdge / normBox;
                BottomMusicBody.Clip = Squircle.Of(new Rect(0, 0, normWidth, 34), 17);
                BottomMusicGlow.Width = normWidth;
            }

            double sideOffset = (pill.Width * scale + normWidth) / 2 + BubbleGap * split - tuck;
            double curX = sideOffset * (1 - normProg) + (_growing ? _growBubbleX : 0);
            double targetBottomY = (pill.Bottom + BubbleGap) * normProg;
            if (!morphingBottom && !_growing)
            {
                var lowerSlide = KeepDockOnDisplay(new Rect((HostWidth - normWidth) / 2 + curX, targetBottomY,
                    normWidth * bottomScale, 34 * bottomScale),
                    _dockDragBottom ? new Vector(_bubbleDrag.Value, _bubbleDragY.Value) : default, fit: true);
                curX += lowerSlide.X;
                targetBottomY += lowerSlide.Y;
            }

            BottomMusicMove.X = morphingBottom
                ? (1 - scale) * normWidth / 2 + _islandShift.Value : curX;
            BottomMusicMove.Y = morphingBottom
                ? _islandShiftY.Value + (pill.Height - BottomMusic.Height) * scale / 2 : targetBottomY;
            BottomMusic.Opacity = morphingBottom
                ? 1 - PlayerLayerOpacity(pill.Height) : Math.Clamp(normProg * 2 - 0.5, 0, 1);
            BottomMusic.IsHitTestVisible = BottomMusicReady;

            double bottomX = (HostWidth - normWidth) / 2 + curX;
            double bottomShapeX = HostWidth / 2 + (bottomX - HostWidth / 2) / scale;
            double bottomShapeY = targetBottomY / scale;
            double bottomShapeW = normWidth * bottomScale / scale;
            double bottomShapeH = 34 * bottomScale / scale;
            if (!morphingBottom)
                bottomShape = new Rect(bottomShapeX, bottomShapeY, bottomShapeW, bottomShapeH);
        }
        else
        {
            BottomMusic.SetVisible(false);
        }
        _bottomMusicRect = bottomShape;
        PlaceCompanionBass(musicWidth);


        // Goo отрисовывает подложки и ободки для пилюли, верхнего пузыря и нижнего острова музыки
        _returnVoiceRim = _returningToBottomMusic ? PlaceReturningVoice(scale) : Rect.Empty;
        Body.SetShape(pill, r, shape, _returningToBottomMusic ? _returnVoiceRim : bottomShape);

        // Единая виртуальная система координат волны (Aura) на все острова и части
        double minLeft = pill.Left;
        double maxRight = pill.Right;
        if (!shape.IsEmpty)
        {
            minLeft = Math.Min(minLeft, shape.Left);
            maxRight = Math.Max(maxRight, shape.Right);
        }
        if (!bottomShape.IsEmpty)
        {
            minLeft = Math.Min(minLeft, bottomShape.Left);
            maxRight = Math.Max(maxRight, bottomShape.Right);
        }
        double clusterWidth = Math.Max(maxRight - minLeft, pill.Width);

        CompactGlow.VirtualWidth = clusterWidth;
        CompactGlow.VirtualOffset = pill.Left - minLeft;

        BubbleGlow.VirtualWidth = clusterWidth;
        BubbleGlow.VirtualOffset = (!shape.IsEmpty ? shape.Left : 0) - minLeft;

        BottomMusicGlow.VirtualWidth = clusterWidth;
        BottomMusicGlow.VirtualOffset = (!bottomShape.IsEmpty ? bottomShape.Left : 0) - minLeft;
    }

    /// <summary>
    /// Нажали на пузырь, и остров открывается из него: растущая форма стартует на месте пузыря и едет к центру,
    /// а прежняя пилюля втягивается в неё, как капля. Вызывать после того, как вид уже выбран.
    /// </summary>
    void BeginGrowFromBubble()
    {
        if (_bubbleRect.IsEmpty || _pillRect.IsEmpty || ShapeOf(_view).Height < CompactMaxHeight) return;

        double scale = Math.Max(_scale.Value, MinScale);
        Rect bubble = !_bottomMusicRect.IsEmpty && _normalTransition.Value > 0.5 ? _bottomMusicRect : _bubbleRect;
        _growFrom = _pillRect;
        _growBubbleX = !_bottomMusicRect.IsEmpty && _normalTransition.Value > 0.5 ? BottomMusicMove.X : BubbleMove.X;
        _growing = true;

        // остров начинает как пузырь: тот же размер и то же место, а прежний размер пилюли остаётся в «капле»
        SeedGrowth(_width, bubble.Width);
        SeedGrowth(_height, Math.Max(bubble.Height, MinPillSize));
        SeedGrowth(_radius, bubble.Height / 2);
        _islandShift.Snap(((bubble.X + bubble.Width / 2) - (_growFrom.X + _growFrom.Width / 2)) * scale);
        _islandShift.Target = 0;
        _bubbleGrow.Snap(0);
        _bubbleGrow.Target = 1;
        StartShapeLoop();
    }

    // Both dock layouts must keep the destination chosen by MorphTo, even without another input event.
    static void SeedGrowth(Spring spring, double start)
    {
        spring.Value = start;
        spring.Velocity = 0;
    }

    void BeginGrowFromBottomMusic(Rect origin)
    {
        if (origin.IsEmpty || _view != View.MediaBig) return;

        double scale = Math.Max(_scale.Value, MinScale);
        _musicReturnWidth = Math.Clamp(origin.Width, CompactMediaWidth, MaxCompactMediaWidth);
        _fadingInBottomPlayer = true;
        SetPlayerLayer(Shared, true, 0);
        SeedGrowth(_width, origin.Width);
        SeedGrowth(_height, Math.Max(origin.Height, MinPillSize));
        SeedGrowth(_radius, origin.Height / 2);
        SeedGrowth(_islandShift, (origin.Left + origin.Width / 2 - HostWidth / 2) * scale);
        SeedGrowth(_islandShiftY, origin.Top * scale);
        StartShapeLoop();
    }

    bool HasBottomMusicDestination(View target) =>
        target == View.Voice && ShowsVoice && IsMediaActive &&
        Settings.DiscordMusicBubble && Settings.DiscordMusicState == DiscordMusicState.Normal;

    static bool NearMusicDock(Spring spring) =>
        Math.Abs(spring.Value - spring.Target) < .45 && Math.Abs(spring.Velocity) < 6;


    Rect PlaceReturningVoice(double scale)
    {
        PillShape voice = ShapeOf(View.Voice);
        // Keep Discord anchored above the shrinking player, using its live avatar view.
        double reveal = Math.Clamp((_islandShiftY.Value - (voice.Height * scale - 6)) / 6, 0, 1);
        ReturnVoiceLayer.SetVisible(reveal > 0);
        ReturnVoiceLayer.Width = voice.Width * scale;
        ReturnVoiceLayer.Height = voice.Height * scale;
        ReturnVoiceLayer.Opacity = reveal;
        FitView(VoiceView, scale, (voice.Height * scale - VoiceView.Height) / 2);
        return reveal <= 0 ? Rect.Empty : new Rect(
            (HostWidth - voice.Width) / 2 - _islandShift.Value / scale,
            -_islandShiftY.Value / scale, voice.Width, voice.Height);
    }

    void RestoreVoiceLayer()
    {
        if (!ReturnVoiceLayer.Children.Contains(VoiceView)) return;
        ReturnVoiceLayer.Children.Remove(VoiceView);
        ReturnVoiceLayer.SetVisible(false);
        Host.Children.Add(VoiceView);
        FitView(VoiceView, 1, 0);
        SetPlayerLayer(VoiceView, false, 0);
    }

    void BeginReturnToBottomMusic()
    {
        _fadingInBottomPlayer = false;
        SetPlayerLayer(MediaBigView, true, MediaBigView.Opacity);
        SetPlayerLayer(Shared, true, Shared.Opacity);
        _returningToBottomMusic = true;
        Host.Children.Remove(VoiceView);
        ReturnVoiceLayer.Children.Add(VoiceView);
        SetPlayerLayer(VoiceView, true, 1);
        UpdateLyric(true);
        if (!_returningToMusicDock)
            _musicReturnWidth = Math.Clamp(_bottomMusicWidth.Target, CompactMediaWidth, MaxCompactMediaWidth);
        _morphing = true;
        TuneMorph(false);
        _islandShift.Target = 0;
        _islandShiftY.Target = ShapeOf(View.Voice).Height + BubbleGap;
        UpdateTargets();
    }

    void FinishReturnToBottomMusic()
    {
        _returningToBottomMusic = false;
        RestoreVoiceLayer();
        View target = TargetView();
        if (target == _view)
        {
            EndGrowFromBubble();
            UpdateTargets();
            return;
        }
        PillShape shape = ShapeOf(target);
        _width.Snap(shape.Width);
        _height.Snap(shape.Height);
        _radius.Snap(shape.Radius);
        if (HasBottomMusicDestination(target))
        {
            SetPlayerLayer(MediaBigView, false, 0);
            SetPlayerLayer(Shared, false, 0);
            _normalTransition.Snap(1);
            _bottomMusicWidth.Snap(_musicReturnWidth);
            _musicBubbleWanted = true;
        }
        _refreshCompanionPointer = target == View.Voice;
        _finishingBottomMusicReturn = HasBottomMusicDestination(target);
        try { MorphTo(target); }
        finally { _finishingBottomMusicReturn = false; }
        UpdateView();
    }

    void SetPlayerLayer(FrameworkElement layer, bool visible, double opacity)
    {
        layer.BeginAnimation(OpacityProperty, null);
        layer.Effect = null;
        FadeScaleOf(layer).AnimateScale(null);
        FadeScaleOf(layer).ScaleX = FadeScaleOf(layer).ScaleY = 1;
        OffsetOf(layer).BeginAnimation(TranslateTransform.XProperty, null);
        layer.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible) ReleaseHiddenView(layer);
        layer.Opacity = opacity;
        layer.IsHitTestVisible = visible && opacity > 0.9;
    }

    void EndGrowFromBubble()
    {
        if (_fadingInBottomPlayer)
        {
            _fadingInBottomPlayer = false;
            if (_view == View.MediaBig)
                MediaBigView.IsHitTestVisible = Shared.IsHitTestVisible = true;
            MediaBigView.Opacity = Shared.Opacity = 1;
        }
        _islandShiftY.Snap(0);
        if (!_growing)
        {
            _islandShift.Snap(0);
            return;
        }
        _growing = false;
        _bubbleGrow.Snap(0);
        _islandShift.Snap(0);
    }

    /// <summary>Прежняя пилюля стоит на месте, пока остров сдвинут, и стягивается к растущей форме.</summary>
    Rect SwallowedPill(Rect pill, double scale)
    {
        double e = Math.Clamp(_bubbleGrow.Value, 0, 1), shift = _islandShift.Value / scale;
        var old = new Rect(_growFrom.X - shift, _growFrom.Y, _growFrom.Width, _growFrom.Height);
        return new Rect(
            old.X + (pill.X - old.X) * e, old.Y + (pill.Y - old.Y) * e,
            old.Width + (pill.Width - old.Width) * e, old.Height + (pill.Height - old.Height) * e);
    }

    void FitViews(double w, double h)
    {
        foreach (FrameworkElement view in _views.Values)
        {
            if (view.Visibility != Visibility.Visible || (_returningToBottomMusic && view == VoiceView)) continue;
            FitView(view, Math.Clamp(Math.Min(w / view.Width, h / view.Height), MinViewScale, MaxViewScale), (h - view.Height) / 2);
        }
    }

    static void FitView(FrameworkElement view, double scale, double offsetY)
    {
        ScaleTransform fit = FitScaleOf(view);
        fit.ScaleX = fit.ScaleY = scale;
        OffsetOf(view).Y = offsetY;
    }

    void EndMorph()
    {
        if (!_morphing || _grab == Grab.Pull) return;
        _morphing = false;
        EndGrowFromBubble();
        foreach (FrameworkElement view in _views.Values) FitView(view, 1, 0);
    }
}
