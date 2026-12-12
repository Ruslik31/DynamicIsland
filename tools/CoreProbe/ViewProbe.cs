using System.Collections;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Interop;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using DynamicIsland;

// Run the real WPF tree in preview mode. Keep test-only reflection outside the app.
static class ViewProbe
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    public static int Run()
    {
        var app = new App();
        app.InitializeComponent();
        bool finished = false;
        app.DispatcherUnhandledException += (_, e) => Console.Error.WriteLine(e.Exception);
        app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var window = app.Windows.OfType<MainWindow>().Single();
                var type = window.GetType();
                var views = (IDictionary)type.GetField("_views", Hidden)!.GetValue(window)!;
                var morph = type.GetMethod("MorphTo", Hidden)!;
                var voice = views.Keys.Cast<object>().Single(k => k.ToString() == "VoiceBig");
                await Task.Delay(350);
                if (Environment.GetCommandLineArgs().Contains("--outside"))
                {
                    await Task.Delay(750);
                    var panel = type.GetProperty("_panel", Hidden)!;
                    var dismiss = type.GetMethod("DismissOutside", Hidden)!.CreateDelegate<Action>(window);
                    var hwnd = new WindowInteropHelper(window).Handle;
                    using var listener = new OutsideClick(HwndSource.FromHwnd(hwnd), dismiss);
                    type.GetField("_outsideClick", Hidden)!.SetValue(window, listener);
                    var inside = window.Island.PointToScreen(new Point(310, 55));
                    var outside = window.PointToScreen(new Point(5, 5));
                    foreach (string name in new[] { "Menu", "Voice", "Player", "Place", "Settings" })
                    {
                        panel.SetValue(window, Enum.Parse(panel.PropertyType, name));
                        if (!(bool)typeof(OutsideClick).GetField("_registered", Hidden)!.GetValue(listener)!)
                            throw new Exception("Mouse input registration failed");
                        listener.Check((int)inside.X, (int)inside.Y);
                        if (panel.GetValue(window)!.ToString() != name) throw new Exception("Inside click closed " + name);
                        var picker = type.GetField("_pickingFiles", Hidden)!;
                        picker.SetValue(window, true);
                        listener.Check((int)outside.X, (int)outside.Y);
                        picker.SetValue(window, false);
                        if (panel.GetValue(window)!.ToString() != name) throw new Exception("Dialog guard failed");
                        type.GetField("_shrinkGraceUntil", Hidden)!.SetValue(window, 9999d);
                        listener.Check((int)outside.X, (int)outside.Y);
                        if (panel.GetValue(window)!.ToString() != "None") throw new Exception("Outside click did not close " + name);
                        Console.WriteLine($"PASS {name} panel state, inside/outside HWND hit test and file dialog guard");
                    }
                    finished = true;
                    app.Shutdown();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--frames"))
                {
                    var small = views.Keys.Cast<object>().Single(k => k.ToString() == "Voice");
                    var idle = views.Keys.Cast<object>().Single(k => k.ToString() == "Idle");
                    var big = views.Keys.Cast<object>().Single(k => k.ToString() == "IdleBig");
                    Console.WriteLine($"Render tier {RenderCapability.Tier >> 16}, glass {Settings.Glass}");
                    var clock = Stopwatch.StartNew();
                    List<double> frames = [];
                    var rectField = type.GetField("_pillRect", Hidden)!;
                    var regionField = type.GetField("_region", Hidden)!;
                    double error = 0, jump = 0, previousHeight = 0;
                    TimeSpan last = TimeSpan.MinValue;
                    void Measure(object? sender, EventArgs args)
                    {
                        var stamp = ((RenderingEventArgs)args).RenderingTime;
                        if (stamp == last) return;
                        last = stamp;
                        frames.Add(clock.Elapsed.TotalMilliseconds);
                        var pill = (Rect)rectField.GetValue(window)!;
                        var regions = ((int L, int T, int R, int B, int Rad)[])regionField.GetValue(window)!;
                        if (pill.IsEmpty || regions.Length == 0) return;
                        var box = window.Island.TransformToAncestor(window).TransformBounds(pill);
                        double dpi = VisualTreeHelper.GetDpi(window).DpiScaleY;
                        error = Math.Max(error, Math.Abs(box.Height - (regions[0].B - regions[0].T) / dpi + 4));
                        if (previousHeight > 0) jump = Math.Max(jump, Math.Abs(previousHeight - box.Height));
                        previousHeight = box.Height;
                    }
                    CompositionTarget.Rendering += Measure;
                    try
                    {
                        foreach (var key in new[] { small, voice, small, voice, idle, big, idle, big, idle, voice })
                        {
                            error = jump = 0;
                            frames.Clear();
                            clock.Restart();
                            morph.Invoke(window, [key]);
                            await Task.Delay(660);
                            var gaps = frames.Zip(frames.Prepend(0d), (now, before) => now - before).Order().ToArray();
                            Console.WriteLine($"{key} {frames.Count} frames in {clock.ElapsedMilliseconds}ms, p95 {gaps[(int)(gaps.Length * .95)]:F1}ms max {gaps.Last():F1}ms regionDiff {error:F1} maxStep {jump:F1} >33ms {gaps.Count(t => t > 33.4)}");
                        }
                    }
                    finally { CompositionTarget.Rendering -= Measure; }
                    finished = true;
                    app.Shutdown();
                    return;
                }
                foreach (var key in views.Keys.Cast<object>().Where(k => !k.Equals(voice)).Append(voice))
                {
                    morph.Invoke(window, [key]);
                    await Task.Delay(200);
                    var card = (FrameworkElement)views[key]!;
                    if (!card.IsVisible || card.Opacity <= 0 || card.ActualWidth <= 0 || card.ActualHeight <= 0)
                        throw new Exception($"Invalid layout for {key}: {card.Visibility} opacity {card.Opacity}, {card.RenderSize}");
                    Console.WriteLine($"PASS {key} {card.RenderSize}");
                }
                finished = true;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            app.Shutdown(finished ? 0 : 1);
        }, DispatcherPriority.ApplicationIdle);
        int result = app.Run();
        return finished ? result : 1;
    }
}
