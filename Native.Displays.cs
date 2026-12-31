using System.Runtime.InteropServices;
using System.Windows;

namespace DynamicIsland;

static partial class Native
{
    internal sealed record Display(IntPtr Handle, string Id, Int32Rect Bounds, bool Primary, double Scale)
    {
        public int WorkHeight { get; init; } = Bounds.Height;
        public string Label => $"Экран {Id.Replace(@"\\.\DISPLAY", "")} · {Bounds.Width}×{Bounds.Height}";
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorDetails
    {
        public int Size;
        public RECT Bounds, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
    }

    delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorDetails(IntPtr monitor, ref MonitorDetails info);

    public static Display[] Displays()
    {
        var list = new List<Display>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorDetails { Size = Marshal.SizeOf<MonitorDetails>() };
            if (GetMonitorDetails(monitor, ref info))
            {
                RECT box = info.Bounds;
                list.Add(new(monitor, info.Name, new(box.Left, box.Top, box.Right - box.Left, box.Bottom - box.Top),
                    (info.Flags & MONITORINFOF_PRIMARY) != 0,
                    GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint dpi, out _) == 0 && dpi > 0 ? dpi / DefaultDpi : 1)
                    { WorkHeight = info.Work.Bottom - info.Work.Top });
            }
            return true;
        }, IntPtr.Zero);
        return list.OrderBy(d => d.Id).ToArray();
    }

    public static IntPtr ActiveMonitor(IntPtr self)
    {
        var window = GetForegroundWindow();
        return window == self || window == IntPtr.Zero || window == GetShellWindow() || IsToolWindow(window)
            ? IntPtr.Zero : MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST);
    }

    internal static Point DisplayPosition(Display display, double windowWidth, double move)
    {
        var bounds = display.Bounds;
        return new Point(bounds.X + Math.Round((bounds.Width - windowWidth * display.Scale) / 2 + move * display.Scale), bounds.Y);
    }

    public static bool PlaceOnDisplay(IntPtr hwnd, Display display, double windowWidth, double move)
    {
        if (!GetWindowRect(hwnd, out RECT window)) return false;
        var pos = DisplayPosition(display, windowWidth, move);
        if (window.Left == (int)pos.X && window.Top == (int)pos.Y) return false;
        return SetWindowPos(hwnd, IntPtr.Zero, (int)pos.X, (int)pos.Y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }
}
