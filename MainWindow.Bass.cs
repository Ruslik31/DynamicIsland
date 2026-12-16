using System.Windows;

namespace DynamicIsland;

public partial class MainWindow
{
    static MainWindow() => BassMascot.AllowMotion = () => !Settings.GameMode && !Settings.Economy;

    BassMascot? _idleBass;

    void Bass_Click(object sender, RoutedEventArgs e)
    {
        Settings.Bass = !Settings.Bass;
        SyncBass();
        RefreshLookPage();
    }

    void SyncBass() => ShowIdleBass(Settings.Bass);

    void ShowIdleBass(bool enabled)
    {
        if (enabled && _idleBass == null)
        {
            _idleBass = (BassMascot)((DataTemplate)Resources["IdleBassMascot"]).LoadContent();
            IdleView.Children.Add(_idleBass);
            MarginBassClock(true);
        }
        else if (!enabled && _idleBass != null)
        {
            IdleView.Children.Remove(_idleBass);
            _idleBass = null;
            MarginBassClock(false);
        }
    }

    void MarginBassClock(bool active) => IdleClock.Margin = active ? new Thickness(0, 0, 50, 0) : new Thickness(0);
}
