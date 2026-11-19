using System.Globalization;
using System.Text.Json;
using Veggify.Models;

namespace Veggify.Services;

public static class ApiClient
{
    public static HttpClient Shared { get; } = Create();
    private static HttpClient Create()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        // Nominatim (OpenStreetMap) usage policy requires an identifying User-Agent.
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Veggify/1.1 (university project)");
        return c;
    }
    /// <summary>Progress/failover messages from background requests; the session shows them in the status bar.</summary>
    public static Action<string>? Notice { get; set; }

    /// <summary>Every request, retry and failover is appended here so a stuck load can be diagnosed.</summary>
    public static string LogPath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Veggify", "network.log");
    private static readonly object LogLock = new();

    public static void Report(string message)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff}  {message}{Environment.NewLine}");
            }
        }
        catch { /* logging must never break the app */ }
        Notice?.Invoke(message);
    }

    public static string N(double v) => v.ToString("F5", CultureInfo.InvariantCulture);

    /// <summary>
    /// GET + parse JSON with retry. Open-Meteo answers 429 when its free-tier rate limit is hit; we honour Retry-After
    /// (or back off exponentially with jitter) instead of failing on the first rejection.
    /// </summary>
    public static async Task<JsonDocument> GetJsonAsync(HttpClient http, string url, CancellationToken ct, int maxAttempts = 5, bool failFastOn429 = false)
    {
        for (int attempt = 0; ; attempt++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string host = new Uri(url).Host;
            try
            {
                using var resp = await http.GetAsync(url, ct);
                Log($"{host} -> HTTP {(int)resp.StatusCode} in {sw.ElapsedMilliseconds} ms (attempt {attempt + 1})");
                if (IsTransient(resp.StatusCode))
                    throw new HttpRequestException($"HTTP {(int)resp.StatusCode}", null, resp.StatusCode);
                if (!resp.IsSuccessStatusCode)
                {
                    // Permanent client error (e.g. 400 for a rejected variable): include the API's reason.
                    string body = await resp.Content.ReadAsStringAsync(ct);
                    throw new HttpRequestException($"HTTP {(int)resp.StatusCode}: {Trim(body)}", null, resp.StatusCode);
                }
                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            }
            catch (Exception ex) when (attempt < maxAttempts - 1 && !ct.IsCancellationRequested && IsRetryable(ex) &&
                                       !(failFastOn429 && ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests }))
            {
                var wait = BackoffFor(attempt, ex);
                if (ex is not HttpRequestException { StatusCode: not null }) Log($"{host} failed after {sw.ElapsedMilliseconds} ms: {ex.GetType().Name} {ex.Message}");
                Notice?.Invoke($"{ChunkLoadException.Reason(ex)}; retrying in {wait.TotalSeconds:0}s...");
                await Task.Delay(wait, ct);
            }
        }
    }

    private static void Log(string m) { try { lock (LogLock) { Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!); File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff}  {m}{Environment.NewLine}"); } } catch { } }

    public static bool IsTransient(System.Net.HttpStatusCode s) => (int)s == 429 || (int)s >= 500 || (int)s == 408;

    public static bool IsRetryable(Exception ex) =>
        ex is TaskCanceledException or InvalidDataException or JsonException or IOException ||
        (ex is HttpRequestException h && (h.StatusCode is null || IsTransient(h.StatusCode.Value)));

    /// <summary>1.5 s, 3 s, 6 s, 12 s ... plus jitter; a 429 waits longer because Open-Meteo limits per minute.</summary>
    public static TimeSpan BackoffFor(int attempt, Exception ex)
    {
        double baseMs = 1500 * Math.Pow(2, attempt);
        if (ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests }) baseMs = Math.Max(baseMs, 8000 * (attempt + 1));
        return TimeSpan.FromMilliseconds(baseMs + Random.Shared.Next(0, 600));
    }

    private static string Trim(string s) => s.Length <= 160 ? s : s[..160] + "…";
}

// ---------- Abstractions (swap implementations without touching the rest of the app) ----------
public interface ITerrainProvider
{
    ChunkManager Chunks { get; }
    Task<TerrainGrid> GetTerrainAsync(GeoPoint center, TerrainOptions options,
                                      IProgress<ChunkProgress>? progress = null, CancellationToken ct = default);
}

public interface IClimateProvider
{
    Task<ClimateProfile> GetAnnualProfileAsync(GeoPoint point, CancellationToken ct = default);
    Task<WeatherReport> GetWeatherAsync(GeoPoint point, CancellationToken ct = default);
}

public interface IGeocoder
{
    Task<GeocodeResult?> SearchAsync(string query, CancellationToken ct = default);
}

public interface IElevationSource
{
    /// <summary>Number of HTTP requests issued so far (for the status bar).</summary>
    int RequestCount { get; }
    Task<double[]> GetElevationsAsync(IReadOnlyList<GeoPoint> points, CancellationToken ct = default);
}

// ---------- Implementations ----------
/// <summary>Open-Meteo elevation API (Copernicus DEM ~90 m): batches of 100 points, bounded concurrency, retry with back-off.</summary>
public sealed class OpenMeteoElevationSource : IElevationSource
{
    private const int BatchSize = 100;                 // API limit: 100 coordinates per request
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(2);     // concurrent HTTP requests (kept low: Open-Meteo rate-limits bursts)
    private int _requests;

    private readonly bool _failFast;
    public OpenMeteoElevationSource(HttpClient http, bool failFast = false) { _http = http; _failFast = failFast; }
    public int RequestCount => Volatile.Read(ref _requests);

    public async Task<double[]> GetElevationsAsync(IReadOnlyList<GeoPoint> points, CancellationToken ct = default)
    {
        var result = new double[points.Count];
        var batches = new List<Task>();
        for (int i = 0; i < points.Count; i += BatchSize)
        {
            int start = i, n = Math.Min(BatchSize, points.Count - i);
            batches.Add(FetchBatchAsync(points, start, n, result, ct));
        }
        await Task.WhenAll(batches);
        return result;
    }

    private async Task FetchBatchAsync(IReadOnlyList<GeoPoint> pts, int start, int n, double[] result, CancellationToken ct)
    {
        string la = string.Join(",", Enumerable.Range(start, n).Select(k => ApiClient.N(pts[k].Latitude)));
        string lo = string.Join(",", Enumerable.Range(start, n).Select(k => ApiClient.N(pts[k].Longitude)));
        string url = $"https://api.open-meteo.com/v1/elevation?latitude={la}&longitude={lo}";

        for (int attempt = 0; ; attempt++)
        {
            TimeSpan delay = TimeSpan.Zero;
            await _gate.WaitAsync(ct);
            try
            {
                Interlocked.Increment(ref _requests);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using var resp = await _http.GetAsync(url, ct);
                ApiClient.Report($"api.open-meteo.com elevation -> HTTP {(int)resp.StatusCode} in {sw.ElapsedMilliseconds} ms (attempt {attempt + 1})");
                if ((int)resp.StatusCode == 429 || (int)resp.StatusCode >= 500)
                    throw new HttpRequestException($"HTTP {(int)resp.StatusCode}", null, resp.StatusCode);
                resp.EnsureSuccessStatusCode();
                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                var arr = doc.RootElement.GetProperty("elevation");
                if (arr.GetArrayLength() != n) throw new InvalidDataException("Unexpected elevation count.");
                for (int k = 0; k < n; k++)
                    result[start + k] = (double)(float)Math.Max(0, arr[k].GetDouble()); // float precision: identical on cache round-trip
                return;
            }
            catch (Exception ex) when (attempt < (_failFast ? 1 : 5) && !ct.IsCancellationRequested && ApiClient.IsRetryable(ex) &&
                                       !(_failFast && ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests }))
            {
                delay = ApiClient.BackoffFor(attempt, ex);   // wait outside the semaphore so others can proceed
            }
            finally { _gate.Release(); }
            await Task.Delay(delay, ct);
        }
    }
}

public sealed class OpenMeteoClimateProvider : IClimateProvider
{
    private readonly HttpClient _http;
    private readonly bool _failFast;
    public OpenMeteoClimateProvider(HttpClient http, bool failFast = false) { _http = http; _failFast = failFast; }

    public async Task<ClimateProfile> GetAnnualProfileAsync(GeoPoint p, CancellationToken ct = default)
    {
        int endYear = DateTime.Now.Year - 1, startYear = endYear - 2; // last 3 complete years
        int years = endYear - startYear + 1;
        string Url(string daily) => "https://archive-api.open-meteo.com/v1/archive" +
            $"?latitude={ApiClient.N(p.Latitude)}&longitude={ApiClient.N(p.Longitude)}" +
            $"&start_date={startYear}-01-01&end_date={endYear}-12-31&daily={daily}&timezone=auto";

        try
        {
            return await FetchAsync(Url(OpenMeteoParser.ArchiveDailyDetailed), years, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.BadRequest } or JsonException && !ct.IsCancellationRequested)
        {
            // Detailed variables unavailable → fall back to temperature + rainfall only.
            return await FetchAsync(Url(OpenMeteoParser.ArchiveDailyBasic), years, ct);
        }
    }

    private async Task<ClimateProfile> FetchAsync(string url, int years, CancellationToken ct)
    {
        using var doc = await ApiClient.GetJsonAsync(_http, url, ct, _failFast ? 2 : 5, _failFast);
        return OpenMeteoParser.ParseArchive(doc.RootElement, years);
    }

    public async Task<WeatherReport> GetWeatherAsync(GeoPoint p, CancellationToken ct = default)
    {
        string baseUrl = $"https://api.open-meteo.com/v1/forecast?latitude={ApiClient.N(p.Latitude)}&longitude={ApiClient.N(p.Longitude)}" +
                         "&forecast_days=7&timezone=auto&wind_speed_unit=kmh&temperature_unit=celsius&precipitation_unit=mm";
        string full = baseUrl + $"&current={OpenMeteoParser.CurrentVars}&hourly={OpenMeteoParser.HourlyVars}&daily={OpenMeteoParser.DailyVars}";
        string minimal = baseUrl + "&current=temperature_2m,weather_code,relative_humidity_2m,wind_speed_10m,is_day" +
                         "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_sum";
        try
        {
            return await FetchAsync(full, p, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.BadRequest } or JsonException && !ct.IsCancellationRequested)
        {
            return await FetchAsync(minimal, p, ct); // keep the card working if an optional variable is rejected
        }
    }

    private async Task<WeatherReport> FetchAsync(string url, GeoPoint p, CancellationToken ct)
    {
        using var doc = await ApiClient.GetJsonAsync(_http, url, ct, _failFast ? 2 : 5, _failFast);
        return OpenMeteoParser.ParseForecast(doc.RootElement, p);
    }
}

/// <summary>OpenStreetMap Nominatim place search.</summary>
public sealed class NominatimGeocoder : IGeocoder
{
    private readonly HttpClient _http;
    public NominatimGeocoder(HttpClient http) => _http = http;

    public async Task<GeocodeResult?> SearchAsync(string query, CancellationToken ct = default)
    {
        string url = $"https://nominatim.openstreetmap.org/search?q={Uri.EscapeDataString(query)}&format=jsonv2&limit=1";
        await using var stream = await _http.GetStreamAsync(url, ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (doc.RootElement.GetArrayLength() == 0) return null;
        var first = doc.RootElement[0];
        double lat = double.Parse(first.GetProperty("lat").GetString()!, CultureInfo.InvariantCulture);
        double lon = double.Parse(first.GetProperty("lon").GetString()!, CultureInfo.InvariantCulture);
        string name = first.GetProperty("display_name").GetString() ?? query;
        var parts = name.Split(',');
        return new GeocodeResult(new GeoPoint(lat, lon), string.Join(",", parts.Take(2)).Trim());
    }
}
