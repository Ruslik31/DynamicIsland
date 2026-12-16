using System.Windows;
using System.Windows.Input;

namespace DynamicIsland;

public partial class MainWindow
{
    const double EdgeOpenDistance = 28;
    readonly DelayedAction _hideAtEdge;
    readonly Spring _edgeShown = new(0, 300, 30), _edgePull = new(0, 440, 26);
    Native.Display? _display;
    Point _edgeStart;
    bool _edgePending, _atEdge, _edgeDragged;

    ModesView ModesPage => PageElement<ModesView>((System.Windows.Controls.Grid)_views[View.Modes], "ModesPanel");
    MixerView MixerPage => PageElement<MixerView>((System.Windows.Controls.Grid)_views[View.Mixer], "MixerPanel");

    bool IsConcealed => !_ringing && (_hiddenByFullscreen || _sentAway || _atEdge);
    bool CanHideAtEdge => !App.Preview && Settings.AutoHide && !_hovered && !_bubbleHovered &&
        _grab == Grab.None && _panel == Panel.None && _transientView == null && !_dragOver &&
        !_ringing && !ShowsVoice && !HasActivity && !_pickingFiles && !_pickingArea && _forcedView == null && _view != View.Loading;

    internal static Native.Display? ChooseDisplay(Native.Display[] screens, string preference, IntPtr active, IntPtr? last)
    {
        var primary = screens.FirstOrDefault(d => d.Primary) ?? screens.FirstOrDefault();
        if (preference == ModesView.Follow)
            return screens.FirstOrDefault(d => d.Handle == active)
                ?? screens.FirstOrDefault(d => d.Handle == last) ?? primary;
        return screens.FirstOrDefault(d => d.Id == preference) ?? primary;
    }

    void FollowWindow()
    {
        if (Settings.Monitor != ModesView.Follow || _panel != Panel.None || _hovered || _bubbleHovered ||
            _grab != Grab.None || EdgeZone.IsMouseOver || EdgeZone.IsMouseCaptured || _dragOver || _pickingArea || _pickingFiles) return;
        IntPtr active = Native.ActiveMonitor(_hwnd);
        if (active != IntPtr.Zero && active != _display?.Handle) CenterOnScreen();
    }

    void ModesChanged(string setting)
    {
        if (setting == nameof(Settings.Monitor)) CenterOnScreen();
        if (setting == nameof(Settings.Mode))
        {
            SyncActivityReader();
            SyncBass();
            SyncBackdrop();
            SyncGlass(true);
            UpdatePointerLyric();
        }
        UpdateView();
        UpdateTargets();
    }

    void RefreshMixer()
    {
        if (!_views.TryGetValue(View.Mixer, out var panel) || App.Preview) return;
        MixerPage.Refresh(_audio);
        if (panel.Height == MixerPage.Height) return;
        panel.Height = MixerPage.Height;
        if (_view == View.Mixer) UpdateTargets();
    }

    void Mixer_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.Mixer);
    void Modes_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.Modes);

    void HideAtEdge()
    {
        _edgePending = false;
        if (!CanHideAtEdge) return;
        _atEdge = true;
        UpdateTargets();
    }

    void UpdateEdge()
    {
        if (!CanHideAtEdge)
        {
            _hideAtEdge.Cancel();
            _edgePending = _atEdge = false;
        }
        else if (!_atEdge && !_edgePending)
        {
            _edgePending = true;
            _hideAtEdge.Start(TimeSpan.FromSeconds(2));
        }

        bool show = _atEdge && !_sentAway && !_hiddenByFullscreen;
        Root.IsHitTestVisible = !_atEdge && !App.Preview;
        if (!show && EdgeZone.IsMouseCaptured) EdgeZone.ReleaseMouseCapture();
        EdgeZone.IsHitTestVisible = show;
        _edgeShown.Target = show ? 1 : 0;
        if (_sentAway || _hiddenByFullscreen) _edgeShown.Snap(0);
    }

    void PlaceEdge()
    {
        double shown = Math.Clamp(_edgeShown.Value, 0, 1);
        EdgeZone.SetVisible(shown > 0.001);
        if (!EdgeZone.IsVisible) return;
        double progress = Math.Clamp(_edgePull.Value / EdgeOpenDistance, 0, 1);
        EdgeMove.Y = _edgePull.Value - (1 - shown) * EdgeZone.Height;
        EdgeHandle.Width = 84 + 24 * progress;
        EdgeZone.Opacity = shown * (0.78 + 0.22 * progress);
    }

    void Edge_Down(object sender, MouseButtonEventArgs e)
    {
        if (!EdgeZone.CaptureMouse()) return;
        _edgeStart = e.GetPosition(this);
        _edgeDragged = false;
        e.Handled = true;
    }

    void Edge_Move(object sender, MouseEventArgs e)
    {
        if (!EdgeZone.IsMouseCaptured) return;
        Vector movement = e.GetPosition(this) - _edgeStart;
        _edgeDragged |= movement.Length >= DragThreshold;
        double down = Math.Max(0, movement.Y);
        _edgePull.Snap(down <= EdgeOpenDistance ? down : EdgeOpenDistance + RubberBand(down - EdgeOpenDistance, MaxPull));
        StartShapeLoop();
    }

    void Edge_LostCapture(object sender, MouseEventArgs e)
    {
        _edgePull.Target = 0;
        StartShapeLoop();
    }

    void Edge_Up(object sender, MouseButtonEventArgs e)
    {
        if (!EdgeZone.IsMouseCaptured) return;
        Vector movement = e.GetPosition(this) - _edgeStart;
        EdgeZone.ReleaseMouseCapture();
        if (movement.Y >= EdgeOpenDistance) ShowPanel(Panel.Menu);
        else if (!_edgeDragged && movement.Length < DragThreshold)
        {
            _atEdge = false;
            UpdateTargets();
            if (_view == View.Media) UpdateLyric(true);
        }
        e.Handled = true;
    }
}
