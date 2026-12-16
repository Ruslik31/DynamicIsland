using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland;

static class PointerProbe
{
    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    public static int Run()
    {
        foreach (bool column in new[] { false, true })
        {
            var center = new Point(-720, -150);
            var baseline = PointerLyric.WindowBounds(center, 240, column, 1);
            foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
            {
                var bounds = PointerLyric.WindowBounds(center, 240, column, scale);
                Verify(bounds.X + bounds.Width / 2 == center.X && bounds.Y + bounds.Height / 2 == center.Y &&
                    Math.Abs(bounds.Width - baseline.Width * scale) <= 4 && Math.Abs(bounds.Height - baseline.Height * scale) <= 4,
                    $"overlay geometry stays centered on a negative monitor at {scale:P0} ({(column ? "column" : "line")})");
            }
        }

        bool hover = false;
        using var overlay = new PointerLyric(new FontFamily("Segoe UI"), () => hover);
        var handle = overlay.Handle;
        const long transparentLayeredToolWindow = 0x20 | 0x80000 | 0x80 | 0x08000000;
        Verify((GetWindowLongPtr(handle, -20).ToInt64() & transparentLayeredToolWindow) == transparentLayeredToolWindow,
            "overlay remains click-through, layered and non-activating");
        overlay.ShowLine("Строка для проверки движения", 0, 5, PointerLyricShape.Line);
        Native.Hide(handle);
        Pump(1200);
        var source = HwndSource.FromHwnd(handle) ?? throw new Exception("missing WPF overlay");
        var root = (ContainerVisual)source.RootVisual;
        Verify(GetWindowRect(handle, out var rect) && rect.Right - rect.Left < 1600 && rect.Bottom - rect.Top < 1000,
            "overlay bounds are local to the lyric, not the virtual desktop");
        Verify((root.Transform as MatrixTransform)?.Matrix == source.CompositionTarget.TransformFromDevice,
            "physical pixel coordinates convert using the HWND's actual DPI");

        foreach (var shape in Enum.GetValues<PointerLyricShape>())
        {
            var text = "Снова строка для проверки";
            overlay.ShowLine(text, 1, 5, shape);
            Native.Hide(handle);
            Pump(1200);
            Verify(root.Children.Count == 1, $"pointer shape {shape} discards its outgoing line");
            var bitmap = new RenderTargetBitmap(1200, 720, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            byte[] pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            Verify(pixels.Any(b => b > 100), $"pointer shape {shape} paints visible glyphs");
        }

        hover = true;
        Pump(1200);
        Verify(root.Children.Count == 0 && !IsWindowVisible(handle), "hover releases rendered lines and hides the HWND");
        overlay.ShowLine("Hidden", 1, 5);
        Verify(root.Children.Count == 0 && !IsWindowVisible(handle), "overlay stays asleep while hovering the island");
        hover = false;
        overlay.ShowLine("Resume", 2, 5);
        Native.Hide(handle);
        Verify(root.Children.Count == 1, "overlay resumes when pointer leaves the island");
        overlay.Dispose();
        overlay.Dispose();
        Verify(!IsWindow(handle) && overlay.Handle == IntPtr.Zero && root.Children.Count == 0, "disposal releases the HWND and visuals");
        return 0;
    }

    static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static void Verify(bool success, string name)
    {
        if (!success) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
}
