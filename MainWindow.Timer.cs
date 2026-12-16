using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static DynamicIsland.Motion;

namespace DynamicIsland;

public partial class MainWindow
{
    const int MaxMinutes = 99;
    const int UrgentSeconds = 10;
    const double BellPivotY = -8;
    const double PausedOpacity = 0.5;
    const double RingNoticeSeconds = 12;
    static readonly TimeSpan RingPeriod = TimeSpan.FromSeconds(1.5);
    static readonly TimeSpan RingSwingTime = TimeSpan.FromSeconds(0.8);

    readonly Countdown _countdown = new();
    readonly Alarm _alarm = new();
    readonly SolidColorBrush _timerTint;
    readonly ScaleTransform _ringPulse = new(1, 1), _bigTimerPulse = new(1, 1);
    bool _ringing, _urgent;
    bool _pauseIconShown = true;
    int _setupMinutes = 25, _shownSeconds = -1;
    const double MaxBubbleDragBack = 24, BubbleDragExtra = 8, BubbleDropShare = 0.6;
    bool _bubbleHovered, _bubblePressed, _bubbleDragging, _bubbleDropArmed, _bubbleDropToNormal, _bubbleDropToCompact;
    double _bubbleDownX, _bubbleDownY;
    Panel _bubbleDownPanel;

    void ApplyTimerTint()
    {
        TimerRing.Stroke = BubbleRing.Stroke = BigRing.Stroke = _timerTint;
        TimerText.Foreground = BubbleText.Foreground = BigTimer.Foreground = BigTimerLabel.Foreground = MenuTimer.Foreground = _timerTint;
        TimerDisc.Fill = _timerTint;
        TimerPauseIcon.Fill = TimerPauseIcon.Stroke = TimerPlayIcon.Fill = TimerPlayIcon.Stroke = _timerTint;
        TimerRing.RenderTransformOrigin = BubbleRing.RenderTransformOrigin = new Point(0.5, 0.5);
        TimerRing.RenderTransform = BubbleRing.RenderTransform = _ringPulse;
        BigTimer.RenderTransformOrigin = new Point(1, 0.5);
        BigTimer.RenderTransform = BigRing.RenderTransform = _bigTimerPulse;
    }

    void StartTimer(TimeSpan total)
    {
        _countdown.Start(total);
        BigTimerLabel.Text = "Таймер · " + DescribeDuration(total);
        _panel = Panel.None;
        SyncTimer();
        UpdateView();
        UpdateTargets();
    }

    void StopTimer()
    {
        _countdown.Stop();
        MenuTimer.Text = "";
        SetUrgent(false);
    }

    static string DescribeDuration(TimeSpan t) =>
        t.TotalSeconds >= 60 ? (int)Math.Round(t.TotalMinutes) + " мин" : (int)t.TotalSeconds + " с";

    void SyncTimer()
    {
        UpdateTickRate();
        bool running = _countdown.IsRunning;
        if (running != _pauseIconShown)
        {
            _pauseIconShown = running;
            SwapIcons(running ? TimerPlayIcon : TimerPauseIcon, running ? TimerPauseIcon : TimerPlayIcon, TimerBigView.IsVisible);
        }
        TimerText.Opacity = BubbleText.Opacity = BigTimer.Opacity = running ? 1 : PausedOpacity;
        _shownSeconds = -1;
        UpdateTimer();
    }

    void UpdateTimer()
    {
        if (!_countdown.IsActive) return;
        TimeSpan left = _countdown.Remaining;
        if (left <= TimeSpan.Zero)
        {
            OnTimerFinished();
            return;
        }

        double share = left / _countdown.Total;
        TimerRing.Progress = BubbleRing.Progress = share;
        if (TimerBigView.IsVisible && _countdown.IsRunning)
            BigRing.BeginAnimation(Ring.ProgressProperty, new DoubleAnimation(share, TickInterval));
        else
        {
            if (BigRing.HasAnimatedProperties) BigRing.BeginAnimation(Ring.ProgressProperty, null);
            BigRing.Progress = share;
        }
        int seconds = (int)Math.Ceiling(left.TotalSeconds);
        if (seconds == _shownSeconds) return;
        _shownSeconds = seconds;
        TimerText.Text = BubbleText.Text = BigTimer.Text = MenuTimer.Text = $"{seconds / 60}:{seconds % 60:00}";

        SetUrgent(seconds <= UrgentSeconds);
        if (_urgent && _countdown.IsRunning) PulseTimer();
    }

    void SetUrgent(bool on)
    {
        if (on == _urgent) return;
        _urgent = on;
        _timerTint.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation((on ? _red : _orange).Color, Ms(300)));
        SyncRim();
    }

    void PulseTimer()
    {
        Pulse(_ringPulse, 1.24);
        Pulse(_bigTimerPulse, 1.05);
    }

    static void Pulse(ScaleTransform scale, double to)
    {
        var beat = new DoubleAnimationUsingKeyFrames { Duration = Ms(460) };
        beat.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        beat.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(460)),
            new SineEase { EasingMode = EasingMode.EaseInOut }));
        scale.AnimateScale(beat);
    }

    void OnTimerFinished()
    {
        string total = DescribeDuration(_countdown.Total);
        StopTimer();
        _ringing = true;
        _alarm.Ring();

        Notify(Glyph.Bell, _orange, "Таймер", "Время вышло · " + total, RingNoticeSeconds, true);
        NoticeTurn.CenterY = BellPivotY;
        NoticeTurn.BeginAnimation(RotateTransform.AngleProperty, Rounds(Sway(TimeSpan.Zero, RingSwingTime, 24, -22, 17, -13, 8, -4, 0)));
        RootMove.BeginAnimation(TranslateTransform.XProperty, Rounds(Sway(TimeSpan.Zero, RingSwingTime * 0.7, -3.5, 3.5, -3, 3, -2, 1.5, -1, 0)));
        Body.StartFlashing(_orange.Color, RingPeriod);
        UpdateTargets();

        static DoubleAnimationUsingKeyFrames Rounds(DoubleAnimationUsingKeyFrames once)
        {
            once.Duration = RingPeriod;
            once.RepeatBehavior = RepeatBehavior.Forever;
            return once;
        }
    }

    void SilenceAlarm()
    {
        if (!_ringing) return;
        _ringing = false;
        _alarm.Stop();
        Body.StopFlashing();
        NoticeTurn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, Ms(160)));
        RootMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, Ms(160)));
    }

    void SetMinutes(int minutes)
    {
        minutes = Math.Clamp(minutes, 1, MaxMinutes);
        if (_setupMinutes == minutes) return;
        _setupMinutes = minutes;
        SetupText.Text = _setupMinutes + ":00";
        SyncTimerPresets();
    }

    void SetupText_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || e.PreviousSize.Width == 0 || SetupMove == null || !SetupText.IsVisible ||
            !SystemParameters.ClientAreaAnimation) return;

        double from = SetupMove.X + (e.PreviousSize.Width - e.NewSize.Width) / 2;
        SetupMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, 0, Ms(240))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        });
    }

    void SyncTimerPresets()
    {
        bool animate = TimerPresets.IsVisible && SystemParameters.ClientAreaAnimation;
        string active = _setupMinutes.ToString();
        foreach (Button chip in TimerPresets.Children.OfType<Button>())
        {
            bool picked = chip.Tag as string == active;
            var target = picked ? _orange.Color.WithAlpha(0.24) : Colors.White.WithAlpha(0.11);
            var old = chip.Background as SolidColorBrush;
            if (old?.GetAnimationBaseValue(SolidColorBrush.ColorProperty) is not Color previous || previous != target)
            {
                var brush = new SolidColorBrush(target);
                if (animate && old != null)
                    brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(old.Color, target, Ms(190))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                        FillBehavior = FillBehavior.Stop
                    });
                else brush.Freeze();
                chip.Background = brush;
            }
            chip.Foreground = picked ? _orange : Brushes.White;
            chip.FontWeight = picked ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    void TimerRow_Click(object sender, RoutedEventArgs e) => ShowPanel(_countdown.IsActive ? Panel.Timer : Panel.TimerSet);

    void TimerLess_Click(object sender, RoutedEventArgs e) => SetMinutes(_setupMinutes - 1);

    void TimerMore_Click(object sender, RoutedEventArgs e) => SetMinutes(_setupMinutes + 1);

    static int TimerPresetMinutes(object sender) => int.Parse((string)((Button)sender).Tag);

    void TimerPreset_Click(object sender, RoutedEventArgs e) => SetMinutes(TimerPresetMinutes(sender));

    void TimerStart_Click(object sender, RoutedEventArgs e) => StartTimer(TimeSpan.FromMinutes(_setupMinutes));

    void TimerToggle_Click(object sender, RoutedEventArgs e)
    {
        _countdown.Toggle();
        SyncTimer();
    }

    void TimerCancel_Click(object sender, RoutedEventArgs e)
    {
        StopTimer();
        ShowPanel(Panel.None);
        UpdateTargets();
    }

    Panel BubblePanelAt(double x)
    {
        var parts = new List<(double Width, Panel Panel)>();
        if (_bubbleMusic.Target > 0) parts.Add((_musicBubbleWidth.Value, Panel.Player));
        if (_bubbleRecord.Target > 0) parts.Add((RecordBubbleWidth, Panel.Record));
        if (_bubbleTimer.Target > 0) parts.Add((TimerBubbleWidth, Panel.Timer));
        if (_bubbleShelf.Target > 0) parts.Add((_shelfBubbleWidth.Value, Panel.Shelf));
        if (_bubbleUpdate.Target > 0) parts.Add((UpdateBubbleWidth, Panel.Update));
        double end = 0;
        foreach ((double width, Panel panel) in parts.SkipLast(1))
        {
            end += width - BubbleOverlap;
            if (x < end + BubbleOverlap / 2) return panel;
        }
        return parts.Count > 0 ? parts[^1].Panel : Panel.None;
    }

    void Bubble_MouseEnter(object sender, MouseEventArgs e)
    {
        _bubbleHovered = true;
        TrackCompanionBassPointer(false, e.GetPosition(Bubble).X);
        UpdateTargets();
    }

    void Bubble_MouseLeave(object sender, MouseEventArgs e)
    {
        _bubbleHovered = false;
        TrackCompanionBassPointer(false, null);
        if (!_bubbleDragging) _bubblePressed = false;
        UpdateTargets();
    }

    void Bubble_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _bubblePressed = true;
        _bubbleDragging = false;
        _bubbleDropToNormal = _bubbleDropToCompact = _bubbleDropArmed = false;
        _bubbleDownX = CursorX;
        _bubbleDownY = CursorY;
        _bubbleDownPanel = BubblePanelAt(e.GetPosition(Bubble).X);
        if (_bubbleDownPanel == Panel.Player) Bubble.CaptureMouse();
        UpdateTargets();
    }

    /// <summary>Пузырь музыки можно взять и перенести на остров: он сожмётся в кружок, развернётся в нормальный или компактный.</summary>
    void Bubble_MouseMove(object sender, MouseEventArgs e)
    {
        TrackCompanionBassPointer(false, e.GetPosition(Bubble).X);
        if (!_bubblePressed || _bubbleDownPanel != Panel.Player || !Bubble.IsMouseCaptured) return;

        double size = Math.Max(_userScale.Value, MinScale);
        double movedX = (CursorX - _bubbleDownX) / size;
        double movedY = (CursorY - _bubbleDownY) / size;
        if (!_bubbleDragging && Math.Abs(movedX) < DragThreshold && Math.Abs(movedY) < DragThreshold) return;

        _bubbleDragging = true;
        bool isNormal = Settings.DiscordMusicState == DiscordMusicState.Normal;

        if (isNormal)
        {
            // Нормальный остров музыки находится под дискордом. При перетаскивании вверх он подтягивается к дискорду и сжимается в компактный
            double reach = BubbleGap + Bubble.Height / 2 + BubbleDragExtra;
            double pull = RubberBand(Math.Max(-movedY, 0), reach);
            _bubbleDragY.Target = -pull + Math.Min(Math.Max(movedY, 0), MaxBubbleDragBack);
            _bubbleDrag.Target = RubberBand(movedX, 40);

            bool armed = pull >= reach * BubbleDropShare || movedY < -15;
            if (armed != _bubbleDropToCompact)
            {
                _bubbleDropToCompact = armed;
                UpdateTargets();
            }
        }
        else
        {
            // Пузырь сбоку (мини или компактный).
            // При перетаскивании вниз он вытягивается в нормальный остров под дискордом
            double reachY = 50;
            double pullY = RubberBand(Math.Max(movedY, 0), reachY);
            _bubbleDragY.Target = pullY;

            bool armedToNormal = pullY >= reachY * BubbleDropShare || movedY > 20;
            if (armedToNormal != _bubbleDropToNormal)
            {
                _bubbleDropToNormal = armedToNormal;
                UpdateTargets();
            }

            if (!_bubbleDropToNormal)
            {
                // При перетаскивании влево на остров переключается между кружком и пилюлей
                double reachX = BubbleGap + Bubble.Width / 2 + BubbleDragExtra;
                double pullX = RubberBand(Math.Max(-movedX, 0), reachX);
                _bubbleDrag.Target = -pullX + Math.Min(Math.Max(movedX, 0), MaxBubbleDragBack);

                bool armed = pullX >= reachX * BubbleDropShare;
                if (armed != _bubbleDropArmed)
                {
                    _bubbleDropArmed = armed;
                    UpdateTargets();
                }
            }
            else
            {
                _bubbleDrag.Target = 0;
                _bubbleDropArmed = false;
            }
        }
        StartShapeLoop();
    }

    void Bubble_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_bubblePressed) return;
        e.Handled = true;

        bool isNormal = Settings.DiscordMusicState == DiscordMusicState.Normal;
        bool dragged = _bubbleDragging;
        bool dropNormal = _bubbleDropToNormal, dropCompact = _bubbleDropToCompact, dropArmed = _bubbleDropArmed;
        _bubblePressed = _bubbleDragging = _bubbleDropArmed = _bubbleDropToNormal = _bubbleDropToCompact = false;
        Bubble.ReleaseMouseCapture();

        if (dragged)
        {
            _bubbleDrag.Target = 0;
            _bubbleDragY.Target = 0;
            _bubbleDrag.Tune(260, 22);
            _bubbleDragY.Tune(260, 22);
            if (isNormal)
            {
                if (dropCompact) Settings.DiscordMusicState = DiscordMusicState.Compact;
            }
            else
            {
                if (dropNormal)
                {
                    Settings.DiscordMusicState = DiscordMusicState.Normal;
                    UpdateLyric(true);
                }
                else if (dropArmed) Settings.DiscordMusicState = Settings.DiscordMusicState == DiscordMusicState.Mini ? DiscordMusicState.Compact : DiscordMusicState.Mini;
            }
            UpdateTargets();
            return;
        }

        Panel clickedPanel = BubblePanelAt(e.GetPosition(Bubble).X);
        if (clickedPanel == Panel.Update)
        {
            ShowPanelAndCheckUpdate(Panel.Update);
            return;
        }
        if (clickedPanel == Panel.Player)
        {
            OpenCompanionPlayer(bottom: false);
            return;
        }
        SelectPanel(clickedPanel);
        UpdateView();
        UpdateTargets();
        BeginGrowFromBubble();
        _collapseTimeout.Start(LongCollapseDelay);
    }

    void Bubble_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_bubbleDragging) return;
        _bubbleDragging = _bubblePressed = _bubbleDropArmed = _bubbleDropToNormal = _bubbleDropToCompact = false;
        _bubbleDrag.Target = 0;
        _bubbleDragY.Target = 0;
        UpdateTargets();
    }

    void BottomMusic_MouseEnter(object sender, MouseEventArgs e)
    {
        _bottomMusicHovered = true;
        TrackCompanionBassPointer(true, e.GetPosition(BottomMusic).X);
        UpdateTargets();
    }

    void BottomMusic_MouseLeave(object sender, MouseEventArgs e)
    {
        _bottomMusicHovered = false;
        TrackCompanionBassPointer(true, null);
        if (!_bottomMusicDragging) _bottomMusicPressed = false;
        UpdateTargets();
    }

    void BottomMusic_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _bottomMusicPressed = true;
        _bottomMusicDragging = false;
        _bottomMusicDropToCompact = false;
        _bottomMusicDownX = CursorX;
        _bottomMusicDownY = CursorY;
        BottomMusic.CaptureMouse();
        UpdateTargets();
    }

    void BottomMusic_MouseMove(object sender, MouseEventArgs e)
    {
        TrackCompanionBassPointer(true, e.GetPosition(BottomMusic).X);
        if (!_bottomMusicPressed || !BottomMusic.IsMouseCaptured) return;

        double size = Math.Max(_userScale.Value, MinScale);
        double movedX = (CursorX - _bottomMusicDownX) / size;
        double movedY = (CursorY - _bottomMusicDownY) / size;
        if (!_bottomMusicDragging && Math.Abs(movedX) < DragThreshold && Math.Abs(movedY) < DragThreshold) return;

        _bottomMusicDragging = true;
        // Перетаскивание вверх к дискорду
        double reach = BubbleGap + BottomMusic.Height / 2 + BubbleDragExtra;
        double pull = RubberBand(Math.Max(-movedY, 0), reach);
        _bubbleDragY.Target = -pull + Math.Min(Math.Max(movedY, 0), MaxBubbleDragBack);
        _bubbleDrag.Target = RubberBand(movedX, 40);

        bool armed = pull >= reach * BubbleDropShare || movedY < -15;
        if (armed != _bottomMusicDropToCompact)
        {
            _bottomMusicDropToCompact = armed;
            UpdateTargets();
        }
        StartShapeLoop();
    }

    void BottomMusic_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_bottomMusicPressed) return;
        e.Handled = true;

        bool dragged = _bottomMusicDragging;
        bool dropCompact = _bottomMusicDropToCompact;
        _bottomMusicPressed = _bottomMusicDragging = _bottomMusicDropToCompact = false;
        BottomMusic.ReleaseMouseCapture();

        if (dragged)
        {
            _bubbleDrag.Target = 0;
            _bubbleDragY.Target = 0;
            _bubbleDrag.Tune(260, 22);
            _bubbleDragY.Tune(260, 22);
            if (dropCompact) Settings.DiscordMusicState = DiscordMusicState.Compact;
            UpdateTargets();
            return;
        }

        OpenCompanionPlayer(bottom: true);
    }

    void OpenCompanionPlayer(bool bottom)
    {
        if (!_returningToMusicDock)
        {
            var dock = bottom ? BottomMusic : Bubble;
            double width = bottom ? dock.ActualWidth : Math.Min(dock.ActualWidth, BubbleMusic.ActualWidth);
            _musicDockScreen = new Rect(dock.PointToScreen(new Point(0, 0)),
                dock.PointToScreen(new Point(width, dock.ActualHeight)));
            _musicDockMode = Settings.DiscordMusicState;
        }
        _returningToMusicDock = false;
        Rect origin = bottom ? _bottomMusicRect : Rect.Empty;
        SelectPanel(Panel.Player);
        _openingFromBottomMusic = !origin.IsEmpty;
        _openingFromMusicDock = true;
        try { UpdateView(); }
        finally { _openingFromBottomMusic = _openingFromMusicDock = false; }
        if (bottom) BeginGrowFromBottomMusic(origin);
        else
        {
            UpdateTargets();
            BeginGrowFromBubble();
        }
        _collapseTimeout.Start(LongCollapseDelay);
    }

    void BottomMusic_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_bottomMusicDragging) return;
        _bottomMusicDragging = _bottomMusicPressed = _bottomMusicDropToCompact = false;
        _bubbleDrag.Target = 0;
        _bubbleDragY.Target = 0;
        UpdateTargets();
    }
}
