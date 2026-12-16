using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace DynamicIsland;

// An owned, transparent decoration band. The changing hit shape of the player window
// can never clip these pixels, and the band never participates in input.
internal sealed class DiscordEarOverlay : IDisposable
{
    readonly DrawingVisual _ink = new();
    HwndSource? _source;
    Rect _band = Rect.Empty;
    PaintState? _lastPaint;
    bool _visible, _broken;

    readonly record struct PaintState(BassMascot.Pose Pose, Matrix Map, Brush? Tint, double Opacity);
    internal IntPtr Handle => _source?.Handle ?? IntPtr.Zero;
    internal Rect DrawingBounds => _ink.Drawing?.Bounds ?? Rect.Empty;
    internal Visual Visual => _ink;

    internal bool Update(IntPtr owner, Visual window, Visual layer, BassMascot mascot, double opacity)
    {
        if (_broken) return false;
        try
        {
            Rect bounds = Native.WindowBounds(owner);
            if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
            {
                Hide();
                return false;
            }
            if (_source == null)
            {
                _source = Native.CreateEarWindow(owner);
                _source.RootVisual = _ink;
            }
            var dpi = VisualTreeHelper.GetDpi(window);
            var band = new Rect(bounds.X, bounds.Y, bounds.Width, Math.Min(bounds.Height, Math.Ceiling(80 * dpi.DpiScaleY)));
            if (band != _band)
            {
                _band = band;
                Native.MoveAndSize(_source.Handle, (int)band.X, (int)band.Y, (int)band.Width, (int)band.Height);
            }

            var transform = layer.TransformToAncestor(window);
            Matrix map = transform is Transform matrix ? matrix.Value : AffineMap(transform);
            map.Scale(dpi.DpiScaleX, dpi.DpiScaleY);
            map.Append(_source.CompositionTarget.TransformFromDevice);
            var state = new PaintState(mascot.CurrentPose, map, mascot.Tint, Math.Clamp(opacity * mascot.Opacity, 0, 1));
            if (state != _lastPaint)
            {
                _lastPaint = state;
                using var dc = _ink.RenderOpen();
                dc.PushOpacity(state.Opacity);
                dc.PushTransform(new MatrixTransform(state.Map));
                mascot.DrawDetachedEars(dc);
                dc.Pop();
                dc.Pop();
            }
            if (!_visible)
            {
                _visible = true;
                Native.ShowQuietly(_source.Handle);
            }
            return true;
        }
        catch (Exception ex)
        {
            _broken = true;
            App.Log(ex);
            Dispose();
            return false;
        }
    }

    static Matrix AffineMap(GeneralTransform transform)
    {
        Point origin = transform.Transform(new(0, 0));
        Vector x = transform.Transform(new(1, 0)) - origin, y = transform.Transform(new(0, 1)) - origin;
        return new Matrix(x.X, x.Y, y.X, y.Y, origin.X, origin.Y);
    }

    internal void KeepOnTop()
    {
        if (_visible && _source != null) Native.KeepOnTop(_source.Handle);
    }

    internal void Hide()
    {
        if (!_visible || _source == null) return;
        _visible = false;
        Native.Hide(_source.Handle);
    }

    public void Dispose()
    {
        _source?.Dispose();
        _source = null;
        _visible = false;
        _lastPaint = null;
        _band = Rect.Empty;
    }
}
