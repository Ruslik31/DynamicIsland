using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using Windows.Devices.Geolocation;

namespace DynamicIsland;

enum Sky
{
    Clear,
    Cloudy,
    Overcast,
    Fog,
    Rain,
    Snow,
    Storm,
}

sealed record Place(string Name, string Region, double Latitude, double Longitude);

sealed class WeatherService : IDisposable
{
    public enum Stage { Off, Loading, Ready, NoPlace, Failed }

    public readonly record struct Hour(int At, int Degrees, Sky Sky, bool Night);

    public sealed record Report(int Degrees, int Feels, int Wind, Sky Sky, bool Night, Hour[] Hours);

    public const int ShownHours = 5;

    const string ForecastUrl = "https://api.open-meteo.com/v1/forecast"
        + "?current=temperature_2m,apparent_temperature,weather_code,wind_speed_10m,is_day"
        + "&hourly=temperature_2m,weather_code,is_day&forecast_hours=6&wind_speed_unit=ms&timezone=auto";
    const string SearchUrl = "https://geocoding-api.open-meteo.com/v1/search?language=ru&format=json";
    const int FoundPlaces = 5, AskedPlaces = 15;
    const uint PlaceAccuracyMeters = 5000;
    const int PlaceDigits = 2;
    static readonly TimeSpan ReadEvery = TimeSpan.FromMinutes(15);
    static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);
    static readonly TimeSpan StaleAfter = TimeSpan.FromHours(2);
    static readonly TimeSpan PlaceAge = TimeSpan.FromHours(1);
    static readonly TimeSpan PlaceTimeout = TimeSpan.FromSeconds(20);
    static readonly HttpClient Http = CreateClient();

    Geolocator? _locator;
    DateTime _readAgainAt, _reportAt;
    CancellationTokenSource? _request;
    bool _disposed;

    public event Action? Changed;

    public Stage State { get; private set; } = Settings.Weather ? Stage.Loading : Stage.Off;

    public Report? Now { get; private set; }

    public async Task RefreshAsync(bool force = false)
    {
        if (_disposed) return;
        if (!Settings.Weather)
        {
            CancelRequest();
            _readAgainAt = default;
            if (State != Stage.Off) Set(Stage.Off);
            return;
        }
        if (_request != null || !force && DateTime.UtcNow < _readAgainAt) return;

        using var request = new CancellationTokenSource();
        _request = request;
        Stage reached = Stage.Failed;
        try
        {
            if (Now == null) Set(Stage.Loading);
            var position = await LocateAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (position is { } place)
            {
                var report = await ReadAsync(place, request.Token);
                request.Token.ThrowIfCancellationRequested();
                Now = report;
                _reportAt = DateTime.UtcNow;
                reached = Stage.Ready;
            }
            else reached = Stage.NoPlace;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            if (ex is not (HttpRequestException or OperationCanceledException)) App.Log(ex);
        }
        finally
        {
            if (ReferenceEquals(_request, request)) _request = null;
        }
        if (request.IsCancellationRequested) return;
        _readAgainAt = DateTime.UtcNow + (reached == Stage.Ready ? ReadEvery : RetryAfter);
        bool fresh = Now != null && DateTime.UtcNow - _reportAt < StaleAfter;
        Set(!Settings.Weather ? Stage.Off : fresh ? Stage.Ready : reached);
    }

    void CancelRequest()
    {
        var request = _request;
        _request = null;
        request?.Cancel();
    }

    public void Dispose()
    {
        _disposed = true;
        CancelRequest();
    }

    public void Relocate()
    {
        CancelRequest();
        Now = null;
        _ = RefreshAsync(true);
    }

    public static async Task<Place[]> SearchAsync(string query, CancellationToken cancel)
    {
        string url = string.Create(CultureInfo.InvariantCulture, $"{SearchUrl}&count={AskedPlaces}&name={Uri.EscapeDataString(query)}");
        using JsonDocument json = await GetJsonAsync(url, cancel);
        if (!json.RootElement.TryGetProperty("results", out JsonElement found)) return [];

        return found.EnumerateArray().Select(place =>
        {
            string name = Text(place, "name");
            string[] around = new[] { Text(place, "admin1"), Text(place, "country") }
                .Where(part => part.Length > 0 && part != name).Distinct().ToArray();
            return new Place(name, string.Join(", ", around), place.GetProperty("latitude").GetDouble(), place.GetProperty("longitude").GetDouble());
        }).DistinctBy(place => (place.Name, place.Region)).Take(FoundPlaces).ToArray();
    }

    static string Text(JsonElement owner, string name) =>
        owner.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    void Set(Stage stage)
    {
        State = stage;
        if (stage != Stage.Ready) Now = null;
        Changed?.Invoke();
    }

    static async Task<JsonDocument> GetJsonAsync(string url, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(Http.Timeout);
        using var stream = await Http.GetStreamAsync(url, deadline.Token);
        return await JsonDocument.ParseAsync(stream, cancellationToken: deadline.Token);
    }

    static async Task<Report> ReadAsync(BasicGeoposition place, CancellationToken token)
    {
        string url = string.Create(CultureInfo.InvariantCulture,
            $"{ForecastUrl}&latitude={Math.Round(place.Latitude, PlaceDigits)}&longitude={Math.Round(place.Longitude, PlaceDigits)}");
        using var json = await GetJsonAsync(url, token);
        return Parse(json.RootElement);
    }

    async Task<BasicGeoposition?> LocateAsync(CancellationToken token)
    {
        if (Settings.Place is { } chosen) return new BasicGeoposition { Latitude = chosen.Latitude, Longitude = chosen.Longitude };

        try
        {
            if (await Geolocator.RequestAccessAsync() != GeolocationAccessStatus.Allowed) return null;
            token.ThrowIfCancellationRequested();
            _locator ??= new Geolocator { DesiredAccuracyInMeters = PlaceAccuracyMeters };
            Geoposition found = await _locator.GetGeopositionAsync(PlaceAge, PlaceTimeout).AsTask(token);
            return found.Coordinate.Point.Position;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static Report Parse(JsonElement root)
    {
        JsonElement now = root.GetProperty("current"), hourly = root.GetProperty("hourly");
        JsonElement times = hourly.GetProperty("time"), degrees = hourly.GetProperty("temperature_2m");
        JsonElement codes = hourly.GetProperty("weather_code"), days = hourly.GetProperty("is_day");

        var hours = new List<Hour>(ShownHours);
        int count = Math.Min(Math.Min(times.GetArrayLength(), degrees.GetArrayLength()),
            Math.Min(codes.GetArrayLength(), days.GetArrayLength()));
        for (int i = 1; i < count && hours.Count < ShownHours; i++)
        {
            if (times[i].ValueKind != JsonValueKind.String ||
                !DateTime.TryParse(times[i].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ||
                degrees[i].ValueKind != JsonValueKind.Number || codes[i].ValueKind != JsonValueKind.Number ||
                days[i].ValueKind != JsonValueKind.Number || !codes[i].TryGetInt32(out int code) ||
                !days[i].TryGetInt32(out int day)) continue;
            hours.Add(new Hour(time.Hour, Whole(degrees[i]), SkyOf(code), day == 0));
        }
        return new Report(Whole(now.GetProperty("temperature_2m")), Whole(now.GetProperty("apparent_temperature")),
            Whole(now.GetProperty("wind_speed_10m")), SkyOf(now.GetProperty("weather_code").GetInt32()),
            now.GetProperty("is_day").GetInt32() == 0, hours.ToArray());
    }

    static int Whole(JsonElement number) => (int)Math.Round(number.GetDouble(), MidpointRounding.AwayFromZero);

    static Sky SkyOf(int code) => code switch
    {
        0 or 1 => Sky.Clear,
        2 => Sky.Cloudy,
        3 => Sky.Overcast,
        45 or 48 => Sky.Fog,
        >= 71 and <= 77 or 85 or 86 => Sky.Snow,
        >= 95 => Sky.Storm,
        _ => Sky.Rain,
    };

    static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DynamicIsland/1.0");
        return http;
    }
}
