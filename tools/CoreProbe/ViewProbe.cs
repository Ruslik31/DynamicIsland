using System.Collections;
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
