using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static DynamicIsland.Motion;

namespace DynamicIsland;

public partial class MainWindow
{
    const double SeekTrackWidth = 260;
    const double SeekHeight = 6, SeekDragHeight = 12, MinSeekHeight = 2;
    const double SeekSquashSpeed = 950, SeekMaxSquash = 0.3;
    const double SeekMaxOvershoot = 11, SeekOvershootResist = 42, SeekOvershootSquash = 0.24;
    const double SeekSettledFraction = 0.02;
    const double SeekHoldSeconds = 1;
    const int NoSeconds = -1;
    const string NoTime = "–:––";

    readonly Spring _seekFill = new(0, 170, 26), _seekHeight = new(SeekHeight, 420, 21);
    readonly Spring _seekSquash = new(0, 320, 22), _seekOvershoot = new(0, 380, 17);
    readonly FrameLoop _seekLoop;
    bool _scrubbing, _overshootRight;
    double _scrubFraction, _scrubHeldUntil;
    (int At, int Left) _seekLabel = (NoSeconds, NoSeconds);
    LyricsService.Line[] _seekLinesFrom = [];
    TimeSpan _seekLinesSpan;
    bool _seekLined;
    (TimeSpan Position, TimeSpan Duration, double Progress, bool Counted)? _lastSeekState;

    (TimeSpan, TimeSpan, double, bool) SeekState => (_media.Position, _media.Duration, _media.Progress, _media.HasBarPosition);

    bool SeekIsConcealed => IsConcealed;

    void WakeSeek()
    {
        if (_view == View.MediaBig && !SeekIsConcealed) _seekLoop.Start();
    }

    void RefreshSeek()
    {
        SeekArea.Cursor = _media.Seekable ? Cursors.Hand : Cursors.Arrow;
        if (_media.IsPlaying || _playerScrolling || _lastSeekState != SeekState ||
            !ReferenceEquals(_playerLines, _seekLinesFrom)) WakeSeek();
    }

    void OnSeekRejected()
    {
        _scrubHeldUntil = 0;
        if (_view == View.Karaoke && _views[View.Karaoke] is KaraokeView karaoke)
            karaoke.ReportRejectedSeek();
        else if (_view == View.MediaBig)
        {
            ShowPlayerAlert("Плеер отклонил перемотку");
            WakeSeek();
        }
    }

    void StartSeekLoop()
    {
        _seekFill.Value = _seekFill.Velocity = 0;
        _seekSquash.Snap(0);
        _seekOvershoot.Snap(0);
        SeekScale.ScaleX = SeekScale.ScaleY = 1;
        _seekLoop.Start();
    }

    bool AdvanceSeek(double dt)
    {
        if (_view == View.Karaoke && !_scrubbing)
        {
            if (SeekIsConcealed || !_media.IsPlaying || _views[View.Karaoke] is not KaraokeView page) return false;
            page.Fill(LyricTime);
            return page.HasLines;
        }
        if ((_view != View.MediaBig || SeekIsConcealed) && !_scrubbing)
        {
            SeekScale.ScaleX = SeekScale.ScaleY = 1;
            return false;
        }

        Point? pointer = SeekArea.IsMouseOver || _scrubbing ? Mouse.GetPosition(SeekArea) : null;
        return AdvancePlayerSeek(dt, pointer);
    }

    bool AdvancePlayerSeek(double dt, Point? pointer)
    {
        double now = _clock.Elapsed.TotalSeconds;
        TimeSpan duration = _media.Duration;
        bool known = duration.TotalSeconds >= 1;
        bool counted = known || _media.HasBarPosition;
        double played = _media.Progress;
        if (!_scrubbing && now < _scrubHeldUntil && Math.Abs(played - _scrubFraction) < SeekSettledFraction) _scrubHeldUntil = 0;
        double shown = _scrubbing || now < _scrubHeldUntil ? _scrubFraction : played;

        double track = SeekArea.ActualWidth > 0 ? SeekArea.ActualWidth : SeekTrackWidth;
        _seekFill.Target = track * shown;
        bool moving = _seekFill.Advance(dt);

        _seekSquash.Target = _scrubbing ? Math.Clamp(Math.Abs(_seekFill.Velocity) / SeekSquashSpeed, 0, 1) : 0;
        moving |= _seekSquash.Advance(dt);

        _seekHeight.Target = _scrubbing ? SeekDragHeight * (1 - SeekMaxSquash * Math.Clamp(_seekSquash.Value, 0, 1)) : SeekHeight;
        moving |= _seekHeight.Advance(dt);

        double overshootTarget = 0;
        if (_scrubbing && pointer is { } atPointer)
        {
            if (atPointer.X < 0) overshootTarget = -SeekMaxOvershoot * (1 - Math.Exp(atPointer.X / SeekOvershootResist));
            else if (atPointer.X > track) overshootTarget = SeekMaxOvershoot * (1 - Math.Exp(-(atPointer.X - track) / SeekOvershootResist));
        }
        if (overshootTarget != 0) _overshootRight = overshootTarget > 0;
        _seekOvershoot.Target = overshootTarget;
        moving |= _seekOvershoot.Advance(dt);
        ApplySeekOvershoot(track);

        double bass = SeekBass(_media.IsPlaying);
        MarkLineStarts(duration);
        // The incoming bar needs current data even on the first frame of the cross-fade.
        if (!_seekLined || SeekPlain.Opacity > 0) moving |= AdvanceBar(SeekPlain);
        if (_seekLined || SeekLines.Opacity > 0) moving |= AdvanceBar(SeekLines);
        FillSungLine();
        AdvancePlayerLyrics(now, dt);

        TimeSpan at = known ? duration * shown : _media.Position;
        var label = counted ? ((int)at.TotalSeconds, known ? (int)(duration - at).TotalSeconds : NoSeconds) : (NoSeconds, NoSeconds);
        if (label != _seekLabel)
        {
            _seekLabel = label;
            PosText.Text = counted ? FormatTime(at) : NoTime;
            RemText.Text = known ? "-" + FormatTime(duration - at) : NoTime;
        }
        if (moving || _media.IsPlaying || _scrubbing || now < _scrubHeldUntil || _playerScrolling)
            return true;
        _lastSeekState = SeekState;
        return false;

        bool AdvanceBar(LineBar bar)
        {
            bar.Thickness = Math.Max(_seekHeight.Value, MinSeekHeight);
            bar.Fill = Math.Clamp(_seekFill.Value, 0, track);
            return bar.Advance(dt, pointer, _scrubbing, Settings.SeekHover, _seekFill.Velocity, _media.IsPlaying, bass);
        }
    }

    void ApplySeekOvershoot(double track)
    {
        double push = Math.Clamp(_seekOvershoot.Value, -SeekMaxOvershoot * 1.4, SeekMaxOvershoot * 1.4);
        if (Math.Abs(push) <= 0.01)
        {
            SeekScale.ScaleX = SeekScale.ScaleY = 1;
            return;
        }
        SeekStretch.RenderTransformOrigin = new Point(_overshootRight ? 0 : 1, 0.5);
        double signed = _overshootRight ? push : -push;
        SeekScale.ScaleX = Math.Max(0.85, 1 + signed / track);
        SeekScale.ScaleY = Math.Max(0.65, 1 - signed / SeekMaxOvershoot * SeekOvershootSquash);
    }

    double SeekBass(bool playing)
    {
        if (!playing) return 0;
        int count = Math.Max(1, Eq.Bars / 3);
        double sum = 0;
        for (int b = 0; b < count; b++) sum += Eq.Level(b);
        return sum / count;
    }

    void MarkLineStarts(TimeSpan duration)
    {
        if (ReferenceEquals(_playerLines, _seekLinesFrom) && duration == _seekLinesSpan) return;

        _seekLinesFrom = _playerLines;
        _seekLinesSpan = duration;
        double seconds = duration.TotalSeconds;
        SeekLines.SetLines(seconds < 1 ? [] : _playerLines.Select(line => line.Time.TotalSeconds / seconds).ToArray(),
            _playerLines.Select(line => line.Text).ToArray());
        SyncSeekStyle(true);
    }

    void SyncSeekStyle(bool animate)
    {
        bool lined = Settings.LineBar && SeekLines.HasMarks;
        if (lined == _seekLined) return;

        _seekLined = lined;
        WakeSeek();
        Duration time = Ms(animate ? 260 : 0);
        SeekLines.BeginAnimation(OpacityProperty, new DoubleAnimation(lined ? 1 : 0, time));
        SeekPlain.BeginAnimation(OpacityProperty, new DoubleAnimation(lined ? 0 : 1, time));
    }

    static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    double SeekFraction(MouseEventArgs e)
    {
        double x = e.GetPosition(SeekArea).X;
        if (_seekLined) x = SeekLines.Snap(x);
        return Math.Clamp(x / SeekArea.ActualWidth, 0, 1);
    }

    void Seek_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (SeekArea.ActualWidth <= 0 || !_media.Seekable) return;

        _scrubbing = true;
        WakeSeek();
        _scrubFraction = SeekFraction(e);
        _seekFill.Tune(780, 48);
        PosText.Foreground = RemText.Foreground = Brushes.White;
        SeekArea.CaptureMouse();
    }

    void Seek_MouseMove(object sender, MouseEventArgs e)
    {
        WakeSeek();
        if (_scrubbing) _scrubFraction = SeekFraction(e);
    }

    void Seek_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_scrubbing) return;

        EndScrub();
        _scrubHeldUntil = _clock.Elapsed.TotalSeconds + SeekHoldSeconds;
        _media.Seek(_scrubFraction);
        SeekArea.ReleaseMouseCapture();
    }

    void Seek_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_scrubbing) EndScrub();
    }

    void EndScrub()
    {
        _scrubbing = false;
        _seekFill.Tune(170, 26);
        PosText.Foreground = RemText.Foreground = _dim;
    }
}
