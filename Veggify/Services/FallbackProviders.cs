using System.Globalization;
using System.Text;
using System.Text.Json;
using Veggify.Models;

namespace Veggify.Services;

// =====================================================================================================
// Backup endpoints. Open-Meteo is tried first; when it rate-limits (HTTP 429) or is down, the request
// fails over immediately to another free service instead of waiting minutes:
//   elevation : Open-Meteo  ->  OpenTopoData (SRTM 30 m)  ->  Open-Elevation (SRTM 90 m)
//   climate   : Open-Meteo archive  ->  NASA POWER climatology
//   weather   : Open-Meteo forecast ->  MET Norway locationforecast
// =====================================================================================================

/// <summary>OpenTopoData public API (SRTM 30 m). Limits: 100 points/request, 1 request/second, 1000/day.</summary>
public sealed class OpenTopoDataElevationSource : IElevationSource
{
    private const int BatchSize = 100;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(1);
    private int _requests;
    public OpenTopoDataElevationSource(HttpClient http) => _http = http;
    public int RequestCount => Volatile.Read(ref _requests);

    public async Task<double[]> GetElevationsAsync(IReadOnlyList<GeoPoint> points, CancellationToken ct = default)
    {
        var result = new double[points.Count];
        for (int i = 0; i < points.Count; i += BatchSize)
        {
            int n = Math.Min(BatchSize, points.Count - i);
            string locs = string.Join("|", Enumerable.Range(i, n).Select(k => $"{ApiClient.N(points[k].Latitude)},{ApiClient.N(points[k].Longitude)}"));
            string url = $"https://api.opentopodata.org/v1/srtm30m?locations={locs}";
            using var doc = await Throttled(url, ct);
            var arr = doc.RootElement.GetProperty("results");
            if (arr.GetArrayLength() != n) throw new InvalidDataException("Unexpected elevation count.");
            double last = 0;
            for (int k = 0; k < n; k++)
            {
                var e = arr[k].GetProperty("elevation");
                double v = e.ValueKind == JsonValueKind.Number ? e.GetDouble() : last;   // null = void/ocean cell
                result[i + k] = (double)(float)Math.Max(0, v);
                last = v;
            }
        }
        return result;
    }

    private async Task<JsonDocument> Throttled(string url, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            await _gate.WaitAsync(ct);
            try
            {
                Interlocked.Increment(ref _requests);
                return await ApiClient.GetJsonAsync(_http, url, ct, maxAttempts: 1);
            }
            catch (Exception ex) when (attempt < 3 && !ct.IsCancellationRequested && ApiClient.IsRetryable(ex))
            { /* retry after the pause below */ }
            finally
            {
                _ = Task.Delay(1100).ContinueWith(_ => _gate.Release());   // keep to 1 request / second
            }
            await Task.Delay(TimeSpan.FromSeconds(2 + attempt * 2), ct);
        }
    }
}

/// <summary>Open-Elevation public API (SRTM 90 m), POST in batches of 100.</summary>
public sealed class OpenElevationSource : IElevationSource
{
    private const int BatchSize = 100;
    private readonly HttpClient _http;
    private int _requests;
    public OpenElevationSource(HttpClient http) => _http = http;
    public int RequestCount => Volatile.Read(ref _requests);

    public async Task<double[]> GetElevationsAsync(IReadOnlyList<GeoPoint> points, CancellationToken ct = default)
    {
        var result = new double[points.Count];
        for (int i = 0; i < points.Count; i += BatchSize)
        {
            int n = Math.Min(BatchSize, points.Count - i);
            var sb = new StringBuilder("{\"locations\":[");
            for (int k = 0; k < n; k++)
            {
                if (k > 0) sb.Append(',');
                sb.Append($"{{\"latitude\":{ApiClient.N(points[i + k].Latitude)},\"longitude\":{ApiClient.N(points[i + k].Longitude)}}}");
            }
            sb.Append("]}");

            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    Interlocked.Increment(ref _requests);
                    using var content = new StringContent(sb.ToString(), Encoding.UTF8, "application/json");
                    using var resp = await _http.PostAsync("https://api.open-elevation.com/api/v1/lookup", content, ct);
                    resp.EnsureSuccessStatusCode();
                    await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                    using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                    var arr = doc.RootElement.GetProperty("results");
                    if (arr.GetArrayLength() != n) throw new InvalidDataException("Unexpected elevation count.");
                    for (int k = 0; k < n; k++) result[i + k] = (double)(float)Math.Max(0, arr[k].GetProperty("elevation").GetDouble());
                    break;
                }
                catch (Exception ex) when (attempt < 2 && !ct.IsCancellationRequested && ApiClient.IsRetryable(ex))
                {
                    await Task.Delay(TimeSpan.FromSeconds(2 + attempt * 3), ct);
                }
            }
        }
        return result;
    }
}

/// <summary>Tries each elevation source in order. A source that just failed is skipped for a minute so a rate limit costs one request, not a long wait.</summary>
public sealed class FallbackElevationSource : IElevationSource
{
    private readonly (string Name, IElevationSource Source)[] _sources;
    private readonly DateTime[] _blockedUntil;
    public FallbackElevationSource(params (string Name, IElevationSource Source)[] sources)
    { _sources = sources; _blockedUntil = new DateTime[sources.Length]; }

    public int RequestCount => _sources.Sum(s => s.Source.RequestCount);

    /// <summary>Name of the source to try first ("auto" keeps the built-in order).</summary>
    public string Preferred { get; set; } = "auto";

    private IEnumerable<int> Order()
    {
        int first = Array.FindIndex(_sources, s => s.Name.Equals(Preferred, StringComparison.OrdinalIgnoreCase));
        if (first >= 0) yield return first;
        for (int i = 0; i < _sources.Length; i++) if (i != first) yield return i;
    }

    public async Task<double[]> GetElevationsAsync(IReadOnlyList<GeoPoint> points, CancellationToken ct = default)
    {
        Exception? last = null;
        bool tried = false;
        for (int pass = 0; pass < 2 && !tried; pass++)   // pass 1 ignores cool-downs, only if every source was blocked
            foreach (int i in Order())
            {
                if (pass == 0 && DateTime.UtcNow < _blockedUntil[i]) continue;
                tried = true;
                try { return await _sources[i].Source.GetElevationsAsync(points, ct); }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    last = ex;
                    _blockedUntil[i] = DateTime.UtcNow.AddSeconds(60);
                    string next = Order().SkipWhile(k => k != i).Skip(1).Select(k => _sources[k].Name).FirstOrDefault() ?? "next source";
                    ApiClient.Report($"{_sources[i].Name}: {ChunkLoadException.Reason(ex)}; trying {next}...");
                }
            }
        throw last ?? new InvalidOperationException("No elevation source available.");
    }
}

/// <summary>Open-Meteo first (no retries on 429), then NASA POWER (climate) / MET Norway (weather).</summary>
public sealed class ResilientClimateProvider : IClimateProvider
{
    private readonly HttpClient _http;
    private readonly OpenMeteoClimateProvider _primary;
    public ResilientClimateProvider(HttpClient http) { _http = http; _primary = new OpenMeteoClimateProvider(http, failFast: true); }

    public async Task<ClimateProfile> GetAnnualProfileAsync(GeoPoint p, CancellationToken ct = default)
    {
        try { return await _primary.GetAnnualProfileAsync(p, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            ApiClient.Report($"Open-Meteo climate: {ChunkLoadException.Reason(ex)}; trying NASA POWER...");
            return await NasaPower.GetClimateAsync(_http, p, ct);
        }
    }

    public async Task<WeatherReport> GetWeatherAsync(GeoPoint p, CancellationToken ct = default)
    {
        try { return await _primary.GetWeatherAsync(p, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            ApiClient.Report($"Open-Meteo forecast: {ChunkLoadException.Reason(ex)}; trying MET Norway...");
            return await MetNorway.GetWeatherAsync(_http, p, ct);
        }
    }
}

/// <summary>NASA POWER monthly climatology (no key). Gives temperature and rainfall, but no ET₀ or rainy days.</summary>
public static class NasaPower
{
    private static readonly string[] Keys = { "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC" };

    public static async Task<ClimateProfile> GetClimateAsync(HttpClient http, GeoPoint p, CancellationToken ct)
    {
        string url = "https://power.larc.nasa.gov/api/temporal/climatology/point?parameters=T2M,T2M_MAX,T2M_MIN,PRECTOTCORR" +
                     $"&community=AG&longitude={ApiClient.N(p.Longitude)}&latitude={ApiClient.N(p.Latitude)}&format=JSON";
        using var doc = await ApiClient.GetJsonAsync(http, url, ct, maxAttempts: 3);
        var par = doc.RootElement.GetProperty("properties").GetProperty("parameter");
        double elev = 0;
        if (doc.RootElement.TryGetProperty("geometry", out var g) && g.TryGetProperty("coordinates", out var c) && c.GetArrayLength() >= 3)
            elev = c[2].GetDouble();

        double V(string param, string key)
        {
            double v = par.GetProperty(param).GetProperty(key).GetDouble();
            return v <= -900 ? double.NaN : v;     // -999 = missing
        }
        var months = new List<MonthlyClimate>();
        for (int m = 0; m < 12; m++)
        {
            int days = DateTime.DaysInMonth(2023, m + 1);
            months.Add(new MonthlyClimate(m + 1, V("T2M", Keys[m]), V("PRECTOTCORR", Keys[m]) * days, V("T2M_MAX", Keys[m]), V("T2M_MIN", Keys[m])));
        }
        return new ClimateProfile(months, elev);
    }
}

/// <summary>MET Norway locationforecast (no key; needs an identifying User-Agent, which ApiClient sets). Fewer variables than Open-Meteo: soil/ET₀ are NaN.</summary>
public static class MetNorway
{
    public static async Task<WeatherReport> GetWeatherAsync(HttpClient http, GeoPoint p, CancellationToken ct)
    {
        string url = $"https://api.met.no/weatherapi/locationforecast/2.0/compact?lat={p.Latitude.ToString("F4", CultureInfo.InvariantCulture)}&lon={p.Longitude.ToString("F4", CultureInfo.InvariantCulture)}";
        using var doc = await ApiClient.GetJsonAsync(http, url, ct, maxAttempts: 3);
        var root = doc.RootElement;
        double elev = double.NaN;
        if (root.TryGetProperty("geometry", out var geo) && geo.GetProperty("coordinates").GetArrayLength() >= 3)
            elev = geo.GetProperty("coordinates")[2].GetDouble();

        var tz = TimeZoneInfo.Local;   // MET gives UTC; show it in the PC's time zone
        DateTime Local(string iso) => TimeZoneInfo.ConvertTime(DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture), tz).DateTime;
        static double D(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;

        var entries = root.GetProperty("properties").GetProperty("timeseries").EnumerateArray().ToList();
        if (entries.Count == 0) throw new InvalidDataException("MET Norway returned no forecast.");

        var hourly = new List<HourlyPoint>();
        var dailyRaw = new List<(DateTime T, double Temp, double Precip, double Wind, double Gust, double Dir, double Uv, int Code)>();
        CurrentConditions? current = null;
        foreach (var e in entries)
        {
            var t = Local(e.GetProperty("time").GetString()!);
            var data = e.GetProperty("data");
            var d = data.GetProperty("instant").GetProperty("details");
            double temp = D(d, "air_temperature"), rh = D(d, "relative_humidity"), cloud = D(d, "cloud_area_fraction");
            double wind = D(d, "wind_speed") * 3.6, gust = D(d, "wind_speed_of_gust") * 3.6, dir = D(d, "wind_from_direction");
            double uv = D(d, "ultraviolet_index_clear_sky"), dew = D(d, "dew_point_temperature");

            double precip = double.NaN; int code = 3; double hours = 1;
            if (data.TryGetProperty("next_1_hours", out var n1))
            { precip = D(n1.GetProperty("details"), "precipitation_amount"); code = Wmo(n1.GetProperty("summary").GetProperty("symbol_code").GetString()); }
            else if (data.TryGetProperty("next_6_hours", out var n6))
            { precip = D(n6.GetProperty("details"), "precipitation_amount"); code = Wmo(n6.GetProperty("summary").GetProperty("symbol_code").GetString()); hours = 6; }

            if (current is null)
                current = new CurrentConditions(t, temp, double.NaN, rh, double.IsNaN(precip) ? 0 : precip, double.IsNaN(precip) ? 0 : precip, 0,
                    (int)(double.IsNaN(cloud) ? 0 : cloud), D(d, "air_pressure_at_sea_level"), double.NaN, wind, dir, gust,
                    t.Hour is >= 6 and < 18, code);

            if (hours == 1)
                hourly.Add(new HourlyPoint(t, temp, rh, dew, double.NaN, double.IsNaN(precip) ? 0 : precip, cloud, wind, gust, uv, double.NaN,
                    double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN,
                    double.NaN, double.NaN, double.NaN));
            dailyRaw.Add((t, temp, double.IsNaN(precip) ? 0 : precip, wind, gust, dir, uv, code));
        }

        var daily = dailyRaw.GroupBy(x => x.T.Date).OrderBy(g => g.Key).Take(7).Select(g =>
        {
            var noon = g.OrderBy(x => Math.Abs(x.T.Hour - 12)).First();
            double uvMax = g.Max(x => double.IsNaN(x.Uv) ? 0 : x.Uv);
            return new DailyPoint(g.Key, noon.Code, g.Max(x => x.Temp), g.Min(x => x.Temp), double.NaN, double.NaN, null, null,
                double.NaN, double.NaN, uvMax, g.Sum(x => x.Precip), g.Sum(x => x.Precip), double.NaN, double.NaN,
                g.Max(x => x.Wind), g.Max(x => x.Gust), noon.Dir, double.NaN, double.NaN);
        }).ToList();

        return new WeatherReport(p, elev, tz.Id, DateTime.Now, current!, hourly, daily);
    }

    /// <summary>MET symbol_code (e.g. "lightrainshowers_day") → closest WMO weather code used by the UI.</summary>
    private static int Wmo(string? symbol)
    {
        string s = (symbol ?? "").Split('_')[0];
        if (s.Contains("thunder")) return 95;
        if (s.Contains("snow")) return 73;
        if (s.Contains("sleet")) return 67;
        bool shower = s.Contains("showers");
        if (s.Contains("heavyrain")) return shower ? 82 : 65;
        if (s.Contains("lightrain")) return shower ? 80 : 61;
        if (s.Contains("rain")) return shower ? 81 : 63;
        if (s.Contains("fog")) return 45;
        return s switch { "clearsky" => 0, "fair" => 1, "partlycloudy" => 2, _ => 3 };
    }
}
