using System.Collections;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland;

static class VisualPortProbe
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    static void Check(bool success, string name)
    {
        if (!success) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    public static async Task Run(MainWindow window, IDictionary views, MethodInfo morph, Type viewType)
    {
        object Key(string name) => Enum.Parse(viewType, name);
        async Task<FrameworkElement> Open(string name)
        {
            var key = Key(name);
            morph.Invoke(window, [key]);
            await Task.Delay(420);
            return (FrameworkElement)views[key]!;
        }

        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static bool Highlighted(Button button) => button.FontWeight == FontWeights.SemiBold;
        await Open("VoiceBig");
        Check(window.VoiceMuteButton.ToolTip == null &&
            !string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetHelpText(window.VoiceMuteButton)),
            "Discord microphone help is accessible without a tooltip");
        await Open("Discord");
        var plugin = Descendants<Button>(window.Host).Single(button => button.IsAncestorOf(window.DiscordUsePluginSwitch));
        Check(plugin.ToolTip == null &&
            !string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetHelpText(plugin)),
            "Discord RPC help is accessible without a tooltip");
        var look = await Open("Look");
        var hoverStrip = (System.Windows.Controls.Primitives.UniformGrid)look.FindName("HoverStrip");
        Check(hoverStrip.Children.OfType<RadioButton>().Count() == 3 && look.FindName("SeekHoverSegments") != null,
            "all three hover effects and the seek effect selector remain");
        var timer = await Open("TimerSet");
        var presets = window.TimerPresets.Children.OfType<Button>().ToArray();
        Check(presets.Length == 5 && Highlighted(presets[3]) && window.SetupText.Text == "25:00",
            "timer opens with the 25 minute preset selected");
        Check(presets.All(button => button.ActualWidth >= 54 && button.ActualHeight >= 30 &&
            Descendants<ContentPresenter>(button).Any()), "timer presets have useful tap targets and rendered labels");
        foreach (var preset in presets)
        {
            Click(preset);
            Check(window.SetupText.Text == preset.Tag + ":00" && presets.Count(Highlighted) == 1 && Highlighted(preset),
                "timer highlights only the active " + preset.Tag + " minute preset");
        }

        Click(presets[1]);
        Click(window.LessButton);
        Check(window.SetupText.Text == "9:00" && !presets.Any(Highlighted), "leading digit can roll away and clears the preset");
        Click(window.MoreButton);
        Check(window.SetupText.Text == "10:00" && Highlighted(presets[1]), "leading digit returns and restores the preset");
        for (int i = 0; i < 10; i++) Click(window.LessButton);
        Check(window.SetupText.Text == "1:00", "timer clamps to one minute");
        for (int i = 0; i < 102; i++) Click(window.MoreButton);
        Check(window.SetupText.Text == "99:00", "timer clamps to 99 minutes");
        Click(presets[0]);
        await Task.Delay(350);
        var cells = (Panel)window.SetupText.Content;
        Check(cells.Children.Count == 4 && cells.Children.OfType<Grid>().All(cell => cell.Children.Count == 1),
            "rapid timer changes release previous glyphs");
        Check(timer.IsVisible && timer.ActualWidth == 350, "wider timer panel matches layout");

        byte[] Frame(Glyph glyph, double phase)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) new MenuArt(dc, Brushes.White, phase).Draw(glyph);
            var image = new RenderTargetBitmap(24, 24, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            var pixels = new byte[24 * 24 * 4];
            image.CopyPixels(pixels, 24 * 4, 0);
            return pixels;
        }

        var drawn = Enum.GetValues<Glyph>().Where(MenuArt.Supports).ToArray();
        Check(drawn.Length >= 35 && drawn.All(glyph =>
        {
            var rest = Frame(glyph, 0);
            var end = Frame(glyph, MenuArt.Duration);
            return rest.Any(value => value != 0) && !rest.SequenceEqual(Frame(glyph, .36)) &&
                rest.Zip(end, (a, b) => Math.Abs(a - b)).Sum() < 256;
        }), "all vector menu icons draw, animate and return to rest");

        var menu = await Open("Menu");
        var gear = Descendants<Icon>(menu).Single(icon => icon.Kind == Glyph.Gear);
        Check(gear.MotionSource is Button && gear.MotionSource.IsAncestorOf(gear), "gear icon uses the containing button as its motion source");
        var loop = (FrameLoop)typeof(Icon).GetField("_loop", Hidden)!.GetValue(gear)!;
        if (SystemParameters.ClientAreaAnimation)
            Check(loop.Running, "shown menu icon runs its motion");
        await Open("Idle");
        Check(!loop.Running, "hidden menu icon releases its frame subscription");
    }
}
