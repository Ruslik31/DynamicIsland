using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using DynamicIsland;

static class ActivityWindowProbe
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCount, YCount, Fill, Flags;
        public short Show, ReservedSize;
        public IntPtr Reserved2, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo
    {
        public IntPtr Process, Thread;
        public uint Pid, Tid;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcess(string application, StringBuilder command, IntPtr processAttributes, IntPtr threadAttributes,
        bool handles, uint flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInfo info);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint timeout);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    public static int Run()
    {
        string application = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7zG.exe");
        if (!File.Exists(application)) throw new FileNotFoundException("7-Zip GUI must be installed for this probe.");
        const uint desktopAccess = 0x01ff;
        const uint timedOut = 258;
        string deskName = "IslandActivityProbe-" + Guid.NewGuid().ToString("N");
        IntPtr desktop = CreateDesktop(deskName, IntPtr.Zero, IntPtr.Zero, 0, desktopAccess, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        var scratch = Directory.CreateTempSubdirectory("island-7zip-activity-");
        string input = Path.Combine(scratch.FullName, "fixture.bin"), archive = Path.Combine(scratch.FullName, "fixture.7z");
        ProcessInfo child = default;
        try
        {
            using (var stream = File.Create(input))
            {
                var chunk = new byte[1 << 20];
                var random = new Random(9);
                for (int i = 0; i < 32; i++) { random.NextBytes(chunk); stream.Write(chunk); }
            }

            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = "WinSta0\\" + deskName };
            var command = new StringBuilder($"\"{application}\" a -t7z -mx=9 -mmt=1 \"{archive}\" \"{input}\"");
            if (!CreateProcess(application, command, IntPtr.Zero, IntPtr.Zero, false, 0,
                    IntPtr.Zero, scratch.FullName, ref startup, out child))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromSeconds(15) && WaitForSingleObject(child.Process, 0) == timedOut)
            {
                if (ActivityService.ReadVisibleWindows(desktop, child.Pid).FirstOrDefault() is { Percent: int progress } live)
                {
                    if (live.Name != "7-Zip" || live.IsDownload) throw new Exception("Archive progress was incorrectly classified as a download");
                    Console.WriteLine($"PASS genuine 7-Zip GUI archive operation detected on an isolated desktop ({progress}%)");
                    return 0;
                }
                Thread.Sleep(35);
            }
            throw new Exception("Genuine 7-Zip did not expose a recognized progress window in time.");
        }
        finally
        {
            if (child.Process != IntPtr.Zero)
            {
                if (WaitForSingleObject(child.Process, 0) == timedOut)
                {
                    TerminateProcess(child.Process, 0);
                    WaitForSingleObject(child.Process, 3000);
                }
                CloseHandle(child.Process);
                CloseHandle(child.Thread);
            }
            CloseDesktop(desktop);
            foreach (var file in scratch.EnumerateFiles()) file.Delete();
            scratch.Delete();
        }
    }
}
