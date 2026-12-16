using System.Windows;

namespace DynamicIsland;

public partial class MainWindow
{
    ActivityService? _activityReader;
    LiveTask[] _activityRows = [];
    long _nextActivityScan;
    bool _activityScanInFlight;

    void OpenActivities_Click(object sender, RoutedEventArgs e) => ShowPanel(Panel.Activities);

    void SyncActivityReader()
    {
        if (App.Preview || _view != View.Activities || !Settings.Activities || Settings.GameMode)
        {
            StopActivityReader();
            if (_views.TryGetValue(View.Activities, out var idle)) ((ActivitiesView)idle).Refresh([]);
            return;
        }

        if (_activityReader == null)
        {
            _activityReader = new ActivityService();
            _nextActivityScan = 0;
        }
        if (_views.TryGetValue(View.Activities, out var view)) ((ActivitiesView)view).Refresh(_activityRows);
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
        if (reader == null || _activityScanInFlight || _clock.ElapsedMilliseconds < _nextActivityScan) return;
        _activityScanInFlight = true;
        try
        {
            var rows = await Task.Run(reader.Read);
            if (!ReferenceEquals(reader, _activityReader) || _view != View.Activities || _activityRows.SequenceEqual(rows)) return;
            _activityRows = rows;
            ApplyActivityRows(rows);
        }
        catch (Exception ex) { App.Log(ex); }
        finally
        {
            _activityScanInFlight = false;
            if (ReferenceEquals(reader, _activityReader))
                _nextActivityScan = _clock.ElapsedMilliseconds + 1500;
        }
    }

    void ApplyActivityRows(LiveTask[] rows)
    {
        if (_views.TryGetValue(View.Activities, out var page)) ((ActivitiesView)page).Refresh(rows);
        if (_view == View.Activities) UpdateTargets();
    }
}
