using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;

namespace DynamicIsland;

public partial class MainWindow
{
    ActivityService? _activityReader;
    LiveTask[] _activityRows = [];
    long _nextActivityScan, _nextActivityWake;
    bool _activityScanInFlight;

    bool HasActivity => _activityRows.Length > 0;
    bool ShowingActivityRing => HasActivity && _view == View.Media && !IsConcealed;

    void OpenActivities_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.Activities);

    void ActivityRing_Down(object sender, MouseButtonEventArgs e) => e.Handled = true;

    void ActivityRing_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CancelGrab();
        ShowPanel(Panel.Activities);
    }

    void SyncActivityReader() => ConfigureActivityReader(!App.Preview && Settings.Activities && !Settings.GameMode);

    void ConfigureActivityReader(bool enabled, Func<ActivityService>? factory = null)
    {
        if (!enabled)
        {
            StopActivityReader();
            ApplyActivityRows([]);
            return;
        }

        if (_activityReader == null)
        {
            _activityReader = factory?.Invoke() ?? new ActivityService();
            _nextActivityScan = _nextActivityWake = 0;
        }
        if (_views.ContainsKey(View.Activities)) ActivitiesPage.Refresh(_activityRows);
        if (_views.ContainsKey(View.Settings)) RefreshActivityCount();
    }

    void StopActivityReader()
    {
        var reader = _activityReader;
        _activityReader = null;
        _activityRows = [];
        reader?.Dispose();
    }

    async Task ScanActivitiesAsync()
    {
        var reader = _activityReader;
        long now = _clock.ElapsedMilliseconds;
        if (reader == null || _activityScanInFlight ||
            (now < _nextActivityScan && (!reader.DownloadsChanged || now < _nextActivityWake))) return;

        _activityScanInFlight = true;
        try
        {
            var rows = await Task.Run(reader.Read);
            if (!ReferenceEquals(reader, _activityReader) || _activityRows.SequenceEqual(rows)) return;
            ApplyActivityRows(rows);
            if (!App.Preview) UpdateView();
        }
        catch (Exception ex) { App.Log(ex); }
        finally
        {
            _activityScanInFlight = false;
            if (ReferenceEquals(reader, _activityReader))
            {
                long after = _clock.ElapsedMilliseconds;
                _nextActivityWake = after + (Settings.Economy ? 4500 : 800);
                _nextActivityScan = after + (Settings.Economy ? 4500 : HasActivity ? 800 : 1800);
            }
        }
    }

    void RefreshActivityCount() => ActivityCount.Text = HasActivity ? _activityRows.Length.ToString() :
        !Settings.Activities ? "Выкл" : Settings.GameMode ? "Пауза" : "Вкл";

    void ApplyActivityRows(LiveTask[] rows)
    {
        _activityRows = rows;
        if (_views.ContainsKey(View.Activities)) ActivitiesPage.Refresh(rows);
        if (_views.ContainsKey(View.Settings)) RefreshActivityCount();
        var item = rows.FirstOrDefault();
        LiveIndicator.DataContext = MediaIndicator.DataContext = item;
        LiveName.Text = item?.Name ?? "";
        LiveMore.Text = rows.Length > 1 ? "+" + (rows.Length - 1) : "";
        LiveValue.Text = item?.Value ?? "";
        string help = item == null ? "" : $"{item.Name} · {item.Value}\n{item.Subtitle}";
        AutomationProperties.SetHelpText(ActivityView, help);
        AutomationProperties.SetHelpText(ActivityHit, help);
        SyncEq();
        if (_view == View.Activities) UpdateTargets();
    }
}
