using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace DynamicIsland;

sealed class MediaService : IDisposable
{
    const string Untitled = "Без названия";
    const string BarSeparator = " – ";
    const int MinPercentToMeasure = 10;
    const int PollPlayingMs = 250, PollPausedMs = 1000;
    const int UnsetYear = 2000;
    const int BarMissesToForget = 3;

    readonly Dispatcher _ui;
    PlayerBar _bar = new();
    readonly SemaphoreSlim _barAccess = new(1, 1);
    Manager? _manager;
    Session? _session;
    Session? _pinned;
    readonly CancellationTokenSource _stop = new();
    int _refreshVersion, _seekVersion;
    bool _disposed, _readingBar;

    string _title = "", _artist = "";
    TimeSpan _position, _duration;
    DateTime _positionAt = DateTime.UtcNow;
    DateTimeOffset _timelineStamp;
    double _rate = 1;
    Status _status;

    bool _noTimeline, _positionEnabled;
    bool _barSearched;
    bool _barFound;
    string _barText = "", _barTitle = "", _barArtist = "";
    TimeSpan _barTime = TimeSpan.MinValue;
    int _barPercent = -1;
    int _barMisses;
    TimeSpan _measuredLength;
    TimeSpan _assumedLength;

    public MediaService(Dispatcher ui) => _ui = ui;

    public event Action? Changed;
    public event Action? SeekRejected;

    public string Title => _title.Length > 0 ? _title : _barTitle;
    public string Artist => _title.Length > 0 ? _artist : _barArtist;
    public string Name => Title.Length > 0 ? Title : SourceApp.Name(Source) is { Length: > 0 } app ? app : Untitled;
    public ImageSource? Art { get; private set; }
    public Color[] Palette { get; private set; } = CoverPalette.Plain;
    public Color Accent => Palette[0];
    public bool IsPlaying { get; private set; }
    bool _previewTrack;
    public bool HasTrack => _previewTrack || (_session != null && (Title.Length > 0 || (_noTimeline && _barSearched && IsLive)));

    internal void SetPreviewTrack(string? title)
    {
        if (!App.Preview) throw new InvalidOperationException("Synthetic tracks require preview mode");
        _title = title ?? "";
        _previewTrack = _title.Length > 0;
    }
    public TimeSpan Duration => _duration;
    public bool HasBarPosition => _noTimeline && _barFound;
    public bool Seekable => _noTimeline ? _barFound : _positionEnabled && _duration.TotalSeconds >= 1;

    public double Progress => _duration.TotalSeconds >= 1 ? Math.Clamp(Position / _duration, 0, 1)
        : HasBarPosition && _barPercent > 0 ? _barPercent / 100.0 : 0;

    public string Source
    {
        get
        {
            try { return _session?.SourceAppUserModelId ?? ""; }
            catch { return ""; }
        }
    }

    public TimeSpan Position
    {
        get
        {
            TimeSpan position = RunningPosition;
            if (position < TimeSpan.Zero || (_noTimeline && !_barFound)) return TimeSpan.Zero;
            bool endless = _noTimeline && _duration <= TimeSpan.Zero;
            return position > _duration && !endless ? _duration : position;
        }
    }

    TimeSpan RunningPosition => IsPlaying ? _position + (DateTime.UtcNow - _positionAt) * _rate : _position;

    bool IsLive => _status is Status.Playing or Status.Paused;

    public void AssumeDuration(TimeSpan length)
    {
        _assumedLength = length;
        if (_noTimeline) UpdateBarDuration();
    }

    public async Task StartAsync()
    {
        var manager = await Manager.RequestAsync();
        if (_disposed || _manager != null) return;
        _manager = manager;
        manager.CurrentSessionChanged += CurrentChanged;
        manager.SessionsChanged += SessionsChanged;
        AttachSession();
        _ = PollAsync(_stop.Token);
    }

    void CurrentChanged(Manager sender, CurrentSessionChangedEventArgs args) => _ui.InvokeAsync(() =>
    {
        if (_disposed) return;
        UnpinIfAnotherPlays();
        AttachSession();
    });

    void SessionsChanged(Manager sender, SessionsChangedEventArgs args) => _ui.InvokeAsync(AttachSession);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _refreshVersion++;
        _seekVersion++;
        _stop.Cancel();
        _stop.Dispose();
        DetachSession();
        _session = _pinned = null;
        _title = _artist = "";
        _duration = _position = TimeSpan.Zero;
        IsPlaying = _noTimeline = false;
        Art = null;
        Palette = CoverPalette.Plain;
        ForgetBar();
        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= CurrentChanged;
            _manager.SessionsChanged -= SessionsChanged;
            _manager = null;
        }
    }

    public bool SwitchSession(int direction)
    {
        try
        {
            var sessions = _manager?.GetSessions();
            if (sessions == null || sessions.Count < 2) return false;

            int count = sessions.Count;
            int at = IndexOf(sessions, session => ReferenceEquals(session, _session));
            if (at < 0) at = IndexOf(sessions, session => SameApp(session, _session));

            _pinned = sessions[at < 0 ? (direction > 0 ? 0 : count - 1) : ((at + direction) % count + count) % count];
            AttachSession();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void TogglePlay() => SendCommand(session => session.TryTogglePlayPauseAsync());

    public void Next() => SendCommand(session => session.TrySkipNextAsync());

    public void Previous() => SendCommand(session => session.TrySkipPreviousAsync());

    public async void Seek(double fraction)
    {
        Session? session = _session;
        if (session == null || !double.IsFinite(fraction) || !Seekable) return;
        int seek = ++_seekVersion;
        if (_noTimeline)
        {
            if (!_barFound) return;
            await _barAccess.WaitAsync();
            try
            {
                if (seek != _seekVersion || !_barFound || !_noTimeline) return;
                var bar = _bar;
                bool sent = await Task.Run(() => bar.Seek(fraction));
                if (seek != _seekVersion || !_noTimeline) return;
                if (!sent) { SeekRejected?.Invoke(); return; }
            }
            finally { _barAccess.Release(); }
            _position = _duration * Math.Clamp(fraction, 0, 1);
            _positionAt = DateTime.UtcNow;
            _barTime = TimeSpan.MinValue;
            _barPercent = -1;
            Changed?.Invoke();
            return;
        }
        var target = _duration * Math.Clamp(fraction, 0, 1);
        await SubmitPositionAsync(seek, target, async () =>
        {
            TimeSpan start = session.GetTimelineProperties().StartTime;
            return await session.TryChangePlaybackPositionAsync((start + target).Ticks);
        });
    }

    async Task SubmitPositionAsync(int seek, TimeSpan target, Func<Task<bool>> send)
    {
        bool accepted;
        try { accepted = await send(); }
        catch { accepted = false; }
        // A later seek, session switch or track change supersedes either outcome.
        if (seek != _seekVersion || _noTimeline || !Seekable) return;
        if (!accepted) { SeekRejected?.Invoke(); return; }
        _position = target;
        _positionAt = DateTime.UtcNow;
        Changed?.Invoke();
    }

    async void SendCommand(Func<Session, IAsyncOperation<bool>> command)
    {
        try { if (_session != null) await command(_session); }
        catch { }
    }

    static int IndexOf(IReadOnlyList<Session> sessions, Func<Session, bool> match)
    {
        for (int i = 0; i < sessions.Count; i++)
            if (match(sessions[i])) return i;
        return -1;
    }

    void UnpinIfAnotherPlays()
    {
        try
        {
            Session? current = _manager?.GetCurrentSession();
            if (current != null && !SameApp(current, _pinned) && IsPlayingSession(current)) _pinned = null;
        }
        catch { }
    }

    static bool SameApp(Session? a, Session? b)
    {
        if (a == null || b == null) return false;
        if (ReferenceEquals(a, b)) return true;
        try { return a.SourceAppUserModelId == b.SourceAppUserModelId; }
        catch { return false; }
    }

    static bool IsPlayingSession(Session session)
    {
        try { return session.GetPlaybackInfo().PlaybackStatus == Status.Playing; }
        catch { return false; }
    }

    void DetachSession()
    {
        if (_session != null)
        {
            try
            {
                _session.MediaPropertiesChanged -= OnProperties;
                _session.PlaybackInfoChanged -= OnPlayback;
                _session.TimelinePropertiesChanged -= OnTimeline;
            }
            catch { }
        }
    }

    void AttachSession()
    {
        if (_disposed) return;
        Session? next = PickSession();
        if (ReferenceEquals(next, _session)) return;
        DetachSession();
        _session = next;
        _bar = new PlayerBar();
        _seekVersion++;
        _timelineStamp = default;
        _title = _artist = "";
        Art = null;
        Palette = CoverPalette.Plain;
        _position = _duration = TimeSpan.Zero;
        _status = default;
        IsPlaying = false;
        _noTimeline = _barSearched = _positionEnabled = false;
        ForgetBar();

        if (_session != null)
        {
            _session.MediaPropertiesChanged += OnProperties;
            _session.PlaybackInfoChanged += OnPlayback;
            _session.TimelinePropertiesChanged += OnTimeline;
        }
        _ = RefreshAsync();
    }

    Session? PickSession()
    {
        try
        {
            if (_pinned != null)
            {
                var sessions = _manager!.GetSessions();
                if (sessions.FirstOrDefault(session => ReferenceEquals(session, _pinned)) is { } exact) return exact;
                if (sessions.FirstOrDefault(session => SameApp(session, _pinned)) is { } pinned) return _pinned = pinned;
                _pinned = null;
            }

            Session? current = _manager?.GetCurrentSession();
            if (current != null && IsPlayingSession(current)) return current;
            return _manager!.GetSessions().FirstOrDefault(IsPlayingSession) ?? current;
        }
        catch
        {
            return null;
        }
    }

    void OnProperties(Session session, MediaPropertiesChangedEventArgs e) => _ui.InvokeAsync(() =>
    {
        if (ReferenceEquals(session, _session)) _ = RefreshAsync();
    });

    void OnPlayback(Session session, PlaybackInfoChangedEventArgs e) => RefreshPlayback(session);
    void OnTimeline(Session session, TimelinePropertiesChangedEventArgs e) => RefreshPlayback(session);

    void RefreshPlayback(Session session) => _ui.InvokeAsync(() =>
    {
        if (!ReferenceEquals(session, _session)) return;
        ReadPlayback();
        ReadTimeline();
        Changed?.Invoke();
    });

    async Task RefreshAsync()
    {
        Session? session = _session;
        int version = ++_refreshVersion;

        if (session == null)
        {
            _title = _artist = "";
            Art = null;
            Palette = CoverPalette.Plain;
            IsPlaying = false;
            Changed?.Invoke();
            return;
        }

        try
        {
            var properties = await session.TryGetMediaPropertiesAsync();
            if (version != _refreshVersion) return;

            string title = properties.Title ?? "";
            string artist = properties.Artist ?? "";
            bool sameTrack = title == _title && artist == _artist;
            if (!sameTrack)
            {
                _seekVersion++;
                _timelineStamp = default;
                _title = title;
                _artist = artist;
                Art = null;
                Palette = CoverPalette.Plain;
                ReadPlayback();
                ReadTimeline();
                Changed?.Invoke();
            }
            if (properties.Thumbnail is { } thumbnail)
            {
                var (art, palette) = await LoadCoverAsync(thumbnail);
                if (version != _refreshVersion) return;
                if (art != null)
                {
                    Art = art;
                    Palette = palette;
                }
            }
            if (!sameTrack && Art == null) return;
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }

        if (version != _refreshVersion) return;
        ReadPlayback();
        ReadTimeline();
        Changed?.Invoke();
    }

    static async Task<(ImageSource? Art, Color[] Palette)> LoadCoverAsync(IRandomAccessStreamReference thumbnail)
    {
        try
        {
            using var source = await thumbnail.OpenReadAsync();
            using var stream = source.AsStreamForRead();
            return await Task.Run(() => CoverPalette.Decode(stream));
        }
        catch
        {
            return (null, CoverPalette.Plain);
        }
    }

    bool ReadPlayback()
    {
        if (_session == null) return false;
        try
        {
            var info = _session.GetPlaybackInfo();
            double rate = info.PlaybackRate is double told && told > 0 ? told : 1;
            return ApplyPlayback(info.PlaybackStatus, rate, info.Controls?.IsPlaybackPositionEnabled == true);
        }
        catch
        {
            return false;
        }
    }

    bool ApplyPlayback(Status status, double rate, bool positionEnabled)
    {
        bool playing = status == Status.Playing;
        bool changed = playing != IsPlaying || rate != _rate || status != _status || positionEnabled != _positionEnabled;
        if (_positionEnabled && !positionEnabled && !_noTimeline) _seekVersion++;
        _positionEnabled = positionEnabled;
        if (playing != IsPlaying || rate != _rate)
        {
            _position = Position;
            _positionAt = DateTime.UtcNow;
            IsPlaying = playing;
            _rate = rate;
        }
        if (status != _status)
        {
            _status = status;
            if (IsLive) _bar.ResetRetry();
            else ForgetBar();
        }
        return changed;
    }

    bool ReadTimeline()
    {
        if (_session == null) return false;
        try
        {
            var timeline = _session.GetTimelineProperties();
            _noTimeline = timeline.LastUpdatedTime.Year < UnsetYear && timeline.EndTime <= timeline.StartTime;
            if (_noTimeline)
            {
                UpdateBarDuration();
                return false;
            }

            TimeSpan duration = timeline.EndTime > timeline.StartTime ? timeline.EndTime - timeline.StartTime : TimeSpan.Zero;
            bool resized = duration != _duration;
            _duration = duration;
            if (timeline.LastUpdatedTime == _timelineStamp) return resized;

            _timelineStamp = timeline.LastUpdatedTime;
            _position = timeline.Position - timeline.StartTime;
            DateTime updated = timeline.LastUpdatedTime.UtcDateTime;
            _positionAt = updated.Year < UnsetYear ? DateTime.UtcNow : updated;
            return true;
        }
        catch
        {
            return false;
        }
    }

    async Task PollAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(IsPlaying ? PollPlayingMs : PollPausedMs, stop);
                if (stop.IsCancellationRequested) return;
                if (ReadPlayback() | ReadTimeline()) Changed?.Invoke();
                if (!_readingBar && _session is { } session && _noTimeline && IsLive)
                    _ = ReadBarAsync(session, Source, _seekVersion);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex) { App.Log(ex); }
        }
    }

    async Task ReadBarAsync(Session session, string app, int seek)
    {
        _readingBar = true;
        try
        {
            if (!PlayerBar.Supports(app)) return;
            if (!_barAccess.Wait(0)) return;
            PlayerBar.Reading? reading;
            var bar = _bar;
            try { reading = await Task.Run(() => bar.Read(app)); }
            finally { _barAccess.Release(); }
            if (ReferenceEquals(session, _session) && seek == _seekVersion && _noTimeline && IsLive)
                ApplyBarReading(reading);
        }
        catch (Exception ex) { App.Log(ex); }
        finally { _readingBar = false; }
    }

    void ApplyBarReading(PlayerBar.Reading? reading)
    {
        bool hadTrack = HasTrack;
        var before = (Title, Artist, _duration, _barFound, _barPercent);
        _barSearched = true;

        if (reading is { } bar)
        {
            _barFound = true;
            if (bar.Text != _barText)
            {
                ForgetBar();
                _barFound = true;
                _barText = bar.Text;
                int dash = bar.Text.IndexOf(BarSeparator, StringComparison.Ordinal);
                (_barArtist, _barTitle) = dash > 0 ? (bar.Text[..dash], bar.Text[(dash + BarSeparator.Length)..]) : ("", bar.Text);
            }
            _barMisses = 0;
            if (bar.Time is { } time && time != _barTime)
            {
                _barTime = _position = time;
                _positionAt = DateTime.UtcNow;
            }
            MeasureLength(bar.Percent);
        }
        else if (_barFound && ++_barMisses >= BarMissesToForget)
        {
            ForgetBar();
        }

        UpdateBarDuration();
        if (HasTrack != hadTrack || before != (Title, Artist, _duration, _barFound, _barPercent)) Changed?.Invoke();
    }

    void MeasureLength(int percent)
    {
        if (percent is < 0 or > 100 || percent == _barPercent) return;

        bool stepped = IsPlaying && percent == _barPercent + 1;
        _barPercent = percent;
        if (!stepped || percent < MinPercentToMeasure) return;

        double length = RunningPosition.TotalSeconds * 100 / (percent - 0.5);
        if (_measuredLength == TimeSpan.Zero || Math.Abs(length - _measuredLength.TotalSeconds) > 50.0 / percent)
            _measuredLength = TimeSpan.FromSeconds(Math.Round(length));
    }

    void UpdateBarDuration()
    {
        if (_assumedLength > TimeSpan.Zero && _barPercent >= 0
            && Math.Abs(RunningPosition / _assumedLength * 100 - _barPercent) > 1.5 + 150 / _assumedLength.TotalSeconds)
            _assumedLength = TimeSpan.Zero;
        _duration = !_barFound ? TimeSpan.Zero : _measuredLength > TimeSpan.Zero ? _measuredLength : _assumedLength;
    }

    void ForgetBar()
    {
        _barFound = false;
        _barText = _barTitle = _barArtist = "";
        _barTime = TimeSpan.MinValue;
        _barPercent = -1;
        _measuredLength = _assumedLength = TimeSpan.Zero;
    }
}
