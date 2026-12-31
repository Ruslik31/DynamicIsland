using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DynamicIsland;

public partial class MainWindow
{
    enum Grab { None, Held, Pull, Move, TrackLean }

    const double DragThreshold = 5;
    const double DragFollow = 0.9;
    const double MaxPull = 96;
    const double PullWidening = 0.4, PullRounding = 0.3;
    const double PullToOpen = 42, LeanToSkip = 40, MaxTrackLean = 44, TrackLeanStretch = .6;
    const double SnapToCentre = 14, ScreenEdgeMargin = 8;
    const double FlickSpeed = 550, FlickMinDistance = 12;
    const double MaxThrowSpeed = 1000;
    const double PointerSpeedSmoothing = 0.03;
    const double PointerRestSeconds = 0.09;
    const double PointerSampleSeconds = 0.004;
    const float WheelVolumeStep = 0.02f;

    Grab _grab;
    Point _grabStart, _pointerLast;
    double _pointerAt;
    Vector _pointerSpeed;
    double _pull, _pullDriftX, _trackLeanDrag, _pressedAtX, _moveGrabX, _moveGrabOffset;

    void Island_MouseEnter(object sender, MouseEventArgs e)
    {
        _hovered = true;
        if (_bassShown.Target > 0) GreetBass();
        if (HasVoiceBass && BassMotionAllowed) _discordBassMotion.Greet(_clock.Elapsed.TotalSeconds);
        _shrinkGraceUntil = 0;
        _collapseTimeout.Cancel();
        UpdateTargets();
    }

    void Island_MouseLeave(object sender, MouseEventArgs e)
    {
        _hovered = false;
        if (_grab == Grab.None) _pressed = false;
        StirLyrics();
        UpdateTargets();
        if (_panel != Panel.None)
        {
            double remaining = _shrinkGraceUntil - _clock.Elapsed.TotalSeconds;
            TimeSpan delay = remaining > 0
                ? TimeSpan.FromSeconds(Math.Max(CollapseDelay.TotalSeconds, remaining))
                : CollapseDelay;
            _collapseTimeout.Start(delay);
        }
    }

    void Root_PreviewDockDown(object sender, MouseButtonEventArgs e)
    {
        if (!AtReturningMusicDock(e.GetPosition(this)) || !Mouse.Capture(Root)) return;
        _musicDockPressed = true;
        e.Handled = true;
    }

    void Root_DockLostCapture(object sender, MouseEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, Root)) _musicDockPressed = false;
    }

    void Root_PreviewDockUp(object sender, MouseButtonEventArgs e)
    {
        if (!_musicDockPressed) return;
        _musicDockPressed = false;
        if (Root.IsMouseCaptured) Root.ReleaseMouseCapture();
        if ((_returningToMusicDock || _view == View.Voice) && MusicDockContains(e.GetPosition(this)))
            OpenCompanionPlayer(_musicDockMode == DiscordMusicState.Normal);
        e.Handled = true;
    }

    void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = true;
        if (_panel == Panel.None && !_ringing && Island.CaptureMouse())
        {
            _grab = Grab.Held;
            _pressedAtX = CursorX;
            _grabStart = _pointerLast = e.GetPosition(this);
            _pointerAt = _clock.Elapsed.TotalSeconds;
            _pointerSpeed = default;
        }
        UpdateTargets();
    }

    void Root_MouseMove(object sender, MouseEventArgs e)
    {
        StirLyrics();
        if (_hovered && (_bassShown.Target > 0 || HasVoiceBass))
        {
            double gaze = Math.Clamp((e.GetPosition(Island).X - HostWidth / 2) / Math.Max(1, _width.Value / 2), -1, 1);
            if (_bassShown.Target > 0) _bassGaze.Target = gaze;
            if (HasVoiceBass) _discordBassMotion.Gaze.Target = gaze;
            StartShapeLoop();
        }
        if (_grab == Grab.None) return;
        Point at = e.GetPosition(this);
        double now = _clock.Elapsed.TotalSeconds, dt = now - _pointerAt;
        if (dt >= PointerSampleSeconds)
        {
            _pointerSpeed += ((at - _pointerLast) / dt - _pointerSpeed) * (1 - Math.Exp(-dt / PointerSpeedSmoothing));
            _pointerLast = at;
            _pointerAt = now;
        }

        Vector moved = (at - _grabStart) / Math.Max(_userScale.Value, MinScale);
        if (_grab == Grab.Held)
        {
            if (Math.Abs(moved.X) < DragThreshold && Math.Abs(moved.Y) < DragThreshold) return;
            if (Math.Abs(moved.X) > Math.Abs(moved.Y))
            {
                BeginHorizontalGrab();
            }
            else
            {
                _grab = Grab.Pull;
                _morphing = true;
            }
        }
        if (_grab == Grab.Pull)
        {
            _pull = Math.Max(moved.Y, 0);
            _pullDriftX = moved.X;
        }
        else if (_grab == Grab.TrackLean) _trackLeanDrag = moved.X;
        else FollowMove();
        UpdateTargets();
    }

    // Окно едет вслед за курсором, поэтому отсчитываем от экрана, а не от окна: внутри окна курсор при этом стоит на месте
    double CursorX => Native.CursorPosition.X / VisualTreeHelper.GetDpi(this).DpiScaleX;
    double CursorY => Native.CursorPosition.Y / VisualTreeHelper.GetDpi(this).DpiScaleY;

    void BeginHorizontalGrab()
    {
        bool discordIsMain = _view is View.Voice or View.VoiceBig;
        if (!discordIsMain && ShouldLeanMain(Settings.TrackSwipe, IsMediaActive)) _grab = Grab.TrackLean;
        else BeginMove();
    }

    void BeginMove()
    {
        _grab = Grab.Move;
        _moveGrabX = _pressedAtX;
        _moveGrabOffset = _moveX.Value;
    }

    void FollowMove()
    {
        (double left, double right) = MoveRange(ShapeOf(_view).Width, _bubbleSplit.Target);
        double offset = Math.Clamp(_moveGrabOffset + CursorX - _moveGrabX, -left, right);
        _moveX.Snap(offset);
        PlaceWindow(ShapeOf(_view).Width);
        StartShapeLoop();
    }

    void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;

        Grab grab = _grab;
        double pulled = _pull, leant = _trackLeanDrag;
        Vector pace = _clock.Elapsed.TotalSeconds - _pointerAt < PointerRestSeconds ? _pointerSpeed / Math.Max(_userScale.Value, MinScale) : default;
        ReleaseGrab();

        if (grab is Grab.None or Grab.Held && TryOpenMusicCompanionAt(e.GetPosition(this))) return;

        switch (grab)
        {
            case Grab.Move:
                break;
            case Grab.TrackLean:
                if (SkipBySwipe(leant, pace.X)) _trackLean.Velocity = Math.Clamp(pace.X, -220, 220);
                break;
            case Grab.Pull when DragDirection(pulled, pace.Y, PullToOpen) <= 0:
                break;
            case Grab.Pull:
                _pullHandleOpened = true;
                ToggleOpen();
                ThrowOpen(pace.Y);
                break;
            default:
                ToggleOpen();
                break;
        }
        UpdateTargets();
    }

    void ToggleOpen()
    {
        if (_view == View.Notice && _noticeOpen is { } open)
        {
            open();
            EndTransient();
            return;
        }
        if (_view == View.Message && _messageOpen is { } openChat)
        {
            openChat();
            EndTransient();
            return;
        }
        if (_ringing || _panel != Panel.None) SelectPanel(Panel.None);
        else SelectPanel(_view == View.Activity ? Panel.Activities : ShowsVoice ? Panel.Voice : IsMediaActive ? Panel.Player : _obs.Recording ? Panel.Record : _countdown.IsActive ? Panel.Timer : Panel.Player);
        UpdateView();
    }

    void ThrowOpen(double pace)
    {
        double thrown = Math.Clamp(pace, 0, MaxThrowSpeed);
        _height.Velocity = Math.Max(_height.Velocity, thrown);
        _width.Velocity = Math.Max(_width.Velocity, thrown / 2);
        _collapseTimeout.Start(LongCollapseDelay);
    }

    internal static bool ShouldLeanMain(bool setting, bool hasMusic) => setting && hasMusic;

    internal static int TrackDirection(double distance, double pace, bool leftNext) =>
        (leftNext ? -1 : 1) * DragDirection(distance, pace, LeanToSkip);

    bool SkipBySwipe(double distance, double pace)
    {
        int way = TrackDirection(distance, pace, Settings.TrackSwipeLeftNext);
        if (way == 0 || !IsMediaActive) return false;
        RememberSkip(way);
        if (way > 0) _media.Next();
        else _media.Previous();
        return true;
    }

    static int DragDirection(double by, double pace, double enough)
    {
        int way = Math.Sign(by);
        double far = Math.Abs(by), on = pace * way;
        if (far >= FlickMinDistance && on >= FlickSpeed) return way;
        return far >= enough && on > -FlickSpeed / 2 ? way : 0;
    }

    void ReleaseGrab()
    {
        if (_grab == Grab.None) return;
        bool dragged = _grab != Grab.Held;
        if (_grab == Grab.Move)
        {
            double target = Math.Abs(_moveX.Value) < SnapToCentre ? 0 : _moveX.Value;
            _moveX.Target = target;
            Settings.Position = (int)Math.Round(target);
        }
        _grab = Grab.None;
        _pull = _pullDriftX = _trackLeanDrag = 0;
        if (dragged) TuneDragSprings(false);
        Island.ReleaseMouseCapture();
    }

    void CancelGrab()
    {
        if (_grab == Grab.None) return;
        _pullHandleOpened = false;
        ReleaseGrab();
        _pressed = false;
    }

    void Island_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_grab == Grab.None) return;
        CancelGrab();
        UpdateTargets();
    }

    void Root_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        CancelGrab();
        SelectPanel(_panel == Panel.Menu ? Panel.None : Panel.Menu);
        UpdateSwitches(false);
        UpdateView();
    }

    void Root_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        e.Handled = true;
        CancelGrab();
        SelectPanel(Panel.None);
        _sentAway = true;
        _awayTimeout.Start(AwayDuration);
        UpdateView();
        UpdateTargets();
    }

    void Root_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        bool up = e.Delta > 0;
        int step = up ? 1 : -1;
        e.Handled = true;
        if (Native.IsCtrlDown) SwitchSource(-step);
        else if (_view == View.Karaoke) return;
        else if (_view == View.TimerSet) SetMinutes(_setupMinutes + step);
        else if (_view == View.Look && SizeRow.IsMouseOver) SetScale(Settings.Scale + step * ScaleStep);
        else if (_view == View.Look && GapRow.IsMouseOver) SetGap(Settings.Gap + step * GapStep);
        else if (_view == View.Look && LookOverflow > 0) ScrollLook(-step);
        else if (ScrollPage(-step)) { }
        else if (_view == View.Shelf && ShelfOverflow > 0) ScrollShelf(-step);
        else if (_view == View.Update && UpdateNotesOverflow > 0) ScrollUpdateNotes(-step);
        else if (_view == View.VoiceBig && AdjustMemberVolume(step)) { }
        else AdjustWheelVolume(step, _audio);
    }

    internal void AdjustWheelVolume(int step, IWheelAudio audio)
    {
        if (_view == View.MediaBig && Settings.AppVolume)
        {
            var result = audio.AdjustAppVolume(_media.Source, step * WheelVolumeStep, out float level);
            if (result == AppVolumeResult.Applied) ShowPlayerVolume(level, false, true);
            else ShowPlayerAlert(result == AppVolumeResult.Unavailable ? "Нет звука на этом выходе" : "Громкость не изменилась");
            return;
        }
        if (IsVolumeAtLimit(step > 0)) OvershootVolume(step > 0);
        else audio.AdjustVolume(step * WheelVolumeStep);
    }
}
