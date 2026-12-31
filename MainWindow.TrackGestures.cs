using System.Windows;
using System.Windows.Media;

namespace DynamicIsland;

public partial class MainWindow
{
    internal enum DockAxis { None, Horizontal, Vertical }

    DockAxis _dockAxis;
    bool _dockDragBottom;
    Point _dockStart, _dockLast;
    Vector _dockDistance, _dockPace;
    double _dockSampleAt;

    // Vertical intentionality is asymmetric: slight downward drift should never dock a horizontal swipe.
    internal static DockAxis ChooseDockAxis(Vector delta)
    {
        double x = Math.Abs(delta.X), y = Math.Abs(delta.Y);
        if (x >= DragThreshold && x >= y * .8) return DockAxis.Horizontal;
        if (y >= DragThreshold + 2 && y > x * 1.35) return DockAxis.Vertical;
        return DockAxis.None;
    }

    internal static Vector DockDragOffset(DockAxis axis, Vector delta, bool bottom)
    {
        if (axis == DockAxis.Horizontal)
            return new(Math.Sign(delta.X) * RubberBand(Math.Abs(delta.X), bottom ? 42 : 29), 0);
        if (axis == DockAxis.Vertical)
        {
            double limit = (bottom && delta.Y < 0 || !bottom && delta.Y > 0) ? 27 : 13;
            return new(0, Math.Sign(delta.Y) * RubberBand(Math.Abs(delta.Y), limit));
        }
        return default;
    }

    internal static bool DockChangesLayout(DockAxis axis, Vector delta, bool bottom) =>
        axis == DockAxis.Vertical && (bottom ? delta.Y <= -30 : delta.Y >= 30);

    Point DockPointer()
    {
        var native = Native.CursorPosition;
        var dpi = VisualTreeHelper.GetDpi(this);
        double scale = Math.Max(_userScale.Value, MinScale);
        return new Point(native.X / (dpi.DpiScaleX * scale), native.Y / (dpi.DpiScaleY * scale));
    }

    void BeginDockDrag(bool bottom)
    {
        _dockDragBottom = bottom;
        _dockAxis = DockAxis.None;
        _dockStart = _dockLast = DockPointer();
        _dockSampleAt = _clock.Elapsed.TotalSeconds;
        _dockDistance = _dockPace = default;
        _bubbleDrag.Snap(0);
        _bubbleDragY.Snap(0);
    }

    void SampleDockDrag()
    {
        var now = _clock.Elapsed.TotalSeconds;
        var at = DockPointer();
        double dt = now - _dockSampleAt;
        if (dt >= PointerSampleSeconds)
        {
            _dockPace += ((at - _dockLast) / dt - _dockPace) * (1 - Math.Exp(-dt / PointerSpeedSmoothing));
            _dockLast = at;
            _dockSampleAt = now;
        }
        _dockDistance = at - _dockStart;
        if (_dockAxis == DockAxis.None) _dockAxis = ChooseDockAxis(_dockDistance);
    }

    void MoveDockDrag()
    {
        SampleDockDrag();
        var offset = DockDragOffset(_dockAxis, _dockDistance, _dockDragBottom);
        _bubbleDrag.Target = offset.X;
        _bubbleDragY.Target = offset.Y;
        StartShapeLoop();
    }

    bool EndDockDrag(bool bottom)
    {
        SampleDockDrag();
        DockAxis axis = _dockAxis;
        var distance = _dockDistance;
        double pace = _clock.Elapsed.TotalSeconds - _dockSampleAt <= PointerRestSeconds ? _dockPace.X : 0;
        CancelDockDrag();
        if (axis == DockAxis.Horizontal) SkipBySwipe(distance.X, pace);
        if (DockChangesLayout(axis, distance, bottom))
        {
            _bubbleDrag.Snap(0);
            _bubbleDragY.Snap(0);
            Settings.DiscordMusicState = bottom ? DiscordMusicState.Compact : DiscordMusicState.Normal;
            SyncDiscordSwitches(true);
            UpdateLyric(true);
        }
        UpdateTargets();
        return axis != DockAxis.None;
    }

    void CancelDockDrag()
    {
        _dockAxis = DockAxis.None;
        _bubbleDrag.Target = _bubbleDragY.Target = 0;
        _bubbleDrag.Tune(260, 24);
        _bubbleDragY.Tune(260, 24);
    }

    internal static Vector LimitDockOffset(Rect dock, Rect viewport, Vector desired, bool fit = false)
    {
        if (dock.IsEmpty || viewport.IsEmpty) return default;
        double Axis(double amount, double low, double high) =>
            high < low ? 0 : fit ? Math.Clamp(amount, low, high) :
            amount == 0 ? 0 : Math.Clamp(amount, Math.Min(low, 0), Math.Max(high, 0));
        return new(Axis(desired.X, viewport.Left - dock.Left, viewport.Right - dock.Right),
            Axis(desired.Y, viewport.Top - dock.Top, viewport.Bottom - dock.Bottom));
    }

    Vector KeepDockOnDisplay(Rect rect, Vector desired, bool fit = false)
    {
        // The entire cluster must travel with Root on its way out and back.
        if (IsConcealed || _offsetY.Value < -.01) return desired;
        if ((!fit && desired.LengthSquared < .0001) || _hwnd == IntPtr.Zero || ActualWidth <= 0 || ActualHeight <= 0) return desired;
        var viewport = new Rect(Root.PointFromScreen(PointToScreen(new Point(2, 1))),
            Root.PointFromScreen(PointToScreen(new Point(Math.Max(2, ActualWidth - 2), Math.Max(1, ActualHeight - 1)))));
        if (_display is { } display)
        {
            var bounds = display.Bounds;
            var monitor = new Rect(Root.PointFromScreen(new Point(bounds.X + 2, bounds.Y + 1)),
                Root.PointFromScreen(new Point(bounds.X + bounds.Width - 2, bounds.Y + bounds.Height - 1)));
            viewport.Intersect(monitor);
        }
        return LimitDockOffset(rect, viewport, desired, fit);
    }
}
