using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DynamicIsland;

// The island normally uses WS_EX_NOACTIVATE, so Deactivated alone misses outside clicks.
// Listen only while a panel is open. Do not capture the pointer or suppress legacy input.
sealed class OutsideClick : IDisposable
{
    const int WmInput = 0x00ff;
    const uint Input = 0x10000003, InputSink = 0x100, Remove = 1;
    const ushort ButtonDown = 0x0001 | 0x0004 | 0x0010; // left, right, middle

    [StructLayout(LayoutKind.Sequential)]
    struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Target; }

    [StructLayout(LayoutKind.Sequential)]
    struct Header { public uint Type, Size; public IntPtr Device, Parameter; }

    [StructLayout(LayoutKind.Sequential)]
    struct MousePacket
    {
        public Header Header;
        public uint FlagsAndPadding;
        public ushort Buttons, Data;
        public uint RawButtons;
        public int X, Y;
        public uint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point { public int X, Y; }

    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(ref Device device, uint count, uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr handle, uint command, out MousePacket packet, ref uint size, uint headerSize);
    [DllImport("user32.dll")] static extern uint GetMessagePos();
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

    readonly HwndSource _source;
    readonly Action _dismiss;
    readonly DispatcherTimer _fallback = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
    bool _registered, _active;
    int _buttons;

    public OutsideClick(HwndSource source, Action dismiss)
    {
        _source = source;
        _dismiss = dismiss;
        _source.AddHook(OnInput);
        _fallback.Tick += Poll;
    }

    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        var device = new Device { Page = 1, Usage = 2, Flags = active ? InputSink : Remove,
            Target = active ? _source.Handle : IntPtr.Zero };
        if (active || _registered)
            _registered = RegisterRawInputDevices(ref device, 1, (uint)Marshal.SizeOf<Device>()) && active;
        if (active && !_registered)
        {
            _buttons = Pressed();
            _fallback.Start();
        }
        else _fallback.Stop();
    }

    IntPtr OnInput(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!_active || message != WmInput) return IntPtr.Zero;
        uint size = (uint)Marshal.SizeOf<MousePacket>();
        uint read = GetRawInputData(lParam, Input, out var packet, ref size, (uint)Marshal.SizeOf<Header>());
        if (read == size && packet.Header.Type == 0 && (packet.Buttons & ButtonDown) != 0)
        {
            uint at = GetMessagePos();
            Check((short)at, (short)(at >> 16));
        }
        return IntPtr.Zero;
    }

    internal void Check(int x, int y)
    {
        if (_active && Native.OutsideShape(_source.Handle, x, y)) _dismiss();
    }

    static int Pressed() => (GetAsyncKeyState(1) < 0 ? 1 : 0) |
        (GetAsyncKeyState(2) < 0 ? 2 : 0) | (GetAsyncKeyState(4) < 0 ? 4 : 0);

    void Poll(object? sender, EventArgs e)
    {
        int now = Pressed();
        int down = now & ~_buttons;
        _buttons = now;
        if (down != 0 && GetCursorPos(out var point)) Check(point.X, point.Y);
    }

    public void Dispose()
    {
        SetActive(false);
        _fallback.Tick -= Poll;
        if (!_source.IsDisposed) _source.RemoveHook(OnInput);
    }
}
