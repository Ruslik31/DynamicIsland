using System.Diagnostics;
using System.Windows.Media;

namespace DynamicIsland;

sealed class FrameLoop
{
    const double LongestStep = 0.05;

    readonly Func<double, bool> _advance;
    readonly double _shortestStep;
    long _last;
    TimeSpan? _renderedAt;

    public FrameLoop(Func<double, bool> advance, double shortestStep = 0, bool useWallClock = false)
    {
        _advance = advance;
        _shortestStep = shortestStep;
        UsesWallClock = useWallClock;
    }

    public bool Running { get; private set; }
    internal bool UsesWallClock { get; }
    internal static double ModeMinimum => LimitForMode(Settings.Mode);
    internal static double LimitForMode(IslandMode mode) => mode is IslandMode.Game or IslandMode.Economy ? 0.031 : 0;

    public void Start()
    {
        if (Running) return;
        Running = true;
        _renderedAt = null;
        _last = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnRendering;
    }

    public void Stop()
    {
        if (!Running) return;
        Running = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    void OnRendering(object? sender, EventArgs e)
    {
        if (!Running) return;
        long now = Stopwatch.GetTimestamp();
        var stamp = ((RenderingEventArgs)e).RenderingTime;
        if (!UsesWallClock && _renderedAt == stamp) return;
        double elapsed = !UsesWallClock && _renderedAt is { } previous && stamp > previous
            ? (stamp - previous).TotalSeconds : Stopwatch.GetElapsedTime(_last, now).TotalSeconds;
        if (elapsed <= 0 || elapsed < Math.Max(_shortestStep, ModeMinimum)) return;

        _renderedAt = stamp;
        _last = now;
        if (!AdvanceSafely(Math.Min(elapsed, LongestStep))) Stop();
    }

    bool AdvanceSafely(double dt)
    {
        try
        {
            return _advance(dt);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return false;
        }
    }
}
