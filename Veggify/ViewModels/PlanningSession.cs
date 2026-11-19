using System.Collections.ObjectModel;
using Veggify.Models;
using Veggify.Rules;
using Veggify.Services;

namespace Veggify.ViewModels;

/// <summary>Application state + orchestration. Depends only on abstractions (DIP).</summary>
public sealed class PlanningSession
{
    private readonly ITerrainProvider _terrainProvider;
    private readonly IClimateProvider _climateProvider;
    private readonly IGeocoder _geocoder;
    private readonly FallbackElevationSource _elevation;

    public PlanningSession()
    {
        var http = ApiClient.Shared;
        _elevation = new FallbackElevationSource(
            ("Open-Meteo", new OpenMeteoElevationSource(http, failFast: true)),
            ("OpenTopoData", new OpenTopoDataElevationSource(http)),
            ("Open-Elevation", new OpenElevationSource(http)));
        var cfg = AppSettings.Current;
        _elevation.Preferred = cfg.ElevationSource;
        AppSettings.Current.Changed += () => _elevation.Preferred = AppSettings.Current.ElevationSource;
        var chunks = new ChunkManager(_elevation, new DiskChunkStore());
        _terrainProvider = new ChunkedTerrainProvider(chunks);
        _climateProvider = new ResilientClimateProvider(http);
        _geocoder = new NominatimGeocoder(http);
        Planner = new PlantingPlanner(CropCatalog.CreateDefault(),
            new SuitabilityEvaluator(new ISuitabilityRule[]
            {
                new TemperatureRule(), new ElevationRule(), new RainfallRule(), new SlopeRule(),
            }));
        Inventory = new ObservableCollection<InventoryItem>(InventoryItem.Defaults());

        // start where the user left off (or at their chosen default place), with their terrain defaults
        var start = (cfg.RememberLastPlace ? cfg.LastPlace : null) ?? cfg.DefaultPlace;
        if (start is not null) { Center = start.Point; LocationName = start.Name; }
        TerrainOptions = new TerrainOptions(cfg.CellMeters, cfg.ChunksPerSide).Normalize();
    }

    public event EventHandler? Updated;           // new analysis data available
    public event EventHandler? StatusChanged;     // progress text changed
    public event EventHandler? CropSelected;      // selected crop changed
    public event EventHandler? WeatherUpdated;    // weather report refreshed
    public event EventHandler<ChunkProgress>? ChunkProgressed; // live per-chunk loading state

    public PlantingPlanner Planner { get; }
    public ObservableCollection<InventoryItem> Inventory { get; }
    public ChunkManager Chunks => _terrainProvider.Chunks;

    public GeoPoint Center { get; private set; } = Presets.All[0].Point;
    public string LocationName { get; private set; } = Presets.All[0].Name;
    public TerrainOptions TerrainOptions { get; private set; } = new();
    public double SideKm => TerrainOptions.SideKm;
    public string Status { get; private set; } = "Ready.";
    public int DataVersion { get; private set; }
    public bool WeatherBusy { get; private set; }

    /// <summary>True while an analysis (terrain + climate + weather) is running.</summary>
    public bool IsLoading { get; private set; }
    /// <summary>Why the last analysis failed completely (null when it worked or is still running).</summary>
    public string? LoadError { get; private set; }
    /// <summary>Why weather is unavailable (null when it loaded).</summary>
    public string? WeatherError { get; private set; }
    /// <summary>Terrain chunks that were estimated because their download failed (0 = all real data).</summary>
    public int EstimatedChunks => Terrain?.Chunks?.EstimatedCount ?? 0;
    public bool HasData => Terrain is not null && SiteClimate is not null;
    private bool _progressLive;

    public TerrainGrid? Terrain { get; private set; }
    public ClimateProfile? Climate { get; private set; }      // raw (reference elevation of the weather model)
    public ClimateProfile? SiteClimate { get; private set; }  // adjusted to mean terrain elevation
    public WeatherReport? Weather { get; private set; }
    public SiteConditions? Site { get; private set; }
    public IReadOnlyList<SuitabilityResult> Ranking { get; private set; } = Array.Empty<SuitabilityResult>();
    public Crop? SelectedCrop { get; private set; }
    public IReadOnlyList<MonthlyForecast> Forecast { get; private set; } = Array.Empty<MonthlyForecast>();
    public FinancialEstimate? Finance { get; private set; }

    public SuitabilityResult? SelectedResult => Ranking.FirstOrDefault(r => r.Crop == SelectedCrop);

    private void SetStatus(string s) { Status = s; StatusChanged?.Invoke(this, EventArgs.Empty); }

    public async Task StartupAsync()
    {
        try { await AnalyzeAsync(Center, LocationName, TerrainOptions); }
        catch { /* AnalyzeAsync already recorded LoadError/Status for the UI */ }
    }

    /// <summary>Re-runs the last analysis. Chunks that loaded before are cached, so only the missing ones hit the network.</summary>
    public async Task RetryAsync()
    {
        if (IsLoading) return;
        try { await AnalyzeAsync(Center, LocationName, TerrainOptions); }
        catch { }
    }

    public Task<GeocodeResult?> SearchAsync(string query) => _geocoder.SearchAsync(query);

    public async Task AnalyzeAsync(GeoPoint center, string label, TerrainOptions options,
                                   IProgress<string>? progress = null, CancellationToken ct = default)
    {
        options = options.Normalize();
        // Never spin forever: give the whole analysis 2 minutes. Chunks already downloaded stay cached for the retry.
        var outer = ct;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        timeoutCts.CancelAfter(TimeSpan.FromMinutes(2));
        ct = timeoutCts.Token;
        ApiClient.Report($"--- analysis start: {center} ---");
        IsLoading = true; LoadError = null; _progressLive = true;
        void Say(string m) { if (!_progressLive) return; progress?.Report(m); SetStatus(m); }
        var notices = new Progress<string>(m => Say(m));      // created on the UI thread: marshals background notices
        ApiClient.Notice = m => ((IProgress<string>)notices).Report(m);
        SetStatus($"Loading {options.Chunks} terrain chunks ({options.CellMeters} m cells, {options.SideKm:0.#} km square)...");

        try
        {
            // Weather, climate and terrain are independent: start all three now.
            var climateTask = _climateProvider.GetAnnualProfileAsync(center, ct);
            var weatherTask = SafeWeatherAsync(center, ct);

            var chunkProgress = new Progress<ChunkProgress>(p =>
            {
                ChunkProgressed?.Invoke(this, p);
                if (p.State is ChunkState.FromCache or ChunkState.Downloaded or ChunkState.Failed)
                    Say($"Terrain chunks {p.Done}/{p.Total}" + (p.Failed > 0 ? $" ({p.Failed} failed)" : "") + "...");
            });
            var terrainTask = _terrainProvider.GetTerrainAsync(center, options, chunkProgress, ct);

            // Weather does not depend on terrain: show it as soon as it arrives, even if terrain is still loading or fails.
            var weather = await weatherTask;
            if (weather is not null) { Weather = weather; WeatherError = null; WeatherUpdated?.Invoke(this, EventArgs.Empty); }

            var terrain = await terrainTask;
            Say("Fetching climate history...");
            var climate = await climateTask;

            Center = center; LocationName = label; TerrainOptions = options;
            Terrain = terrain; Climate = climate; Weather = weather ?? Weather;
            SiteClimate = climate.AdjustTo(terrain.MeanElevation);
            Site = new SiteConditions(terrain.MeanElevation, terrain.MeanSlopeDeg, SiteClimate.MeanTempC, SiteClimate.AnnualRainMm);
            Ranking = Planner.Rank(Site);
            SelectedCrop = Ranking[0].Crop;
            Recompute();
            DataVersion++;

            var cfg = AppSettings.Current;
            cfg.LastPlace = new SavedPlace { Name = label, Lat = center.Latitude, Lon = center.Longitude };
            cfg.Save();

            _progressLive = false;   // late Progress<T> callbacks must not overwrite the final message
            var map = terrain.Chunks;
            int est = map?.EstimatedCount ?? 0;
            SetStatus(est > 0
                ? $"Loaded {(map?.Placements.Count ?? 0) - est} of {map?.Placements.Count} terrain chunks; {est} estimated. Press Retry to fetch the rest."
                : $"Analysis complete: {map?.Placements.Count ?? 0} chunks ({map?.CachedCount ?? 0} from cache).");
            IsLoading = false;
            Updated?.Invoke(this, EventArgs.Empty);
            WeatherUpdated?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException) when (outer.IsCancellationRequested)
        {
            _progressLive = false; IsLoading = false;
            SetStatus("Cancelled.");
            throw;
        }
        catch (Exception ex)
        {
            _progressLive = false; IsLoading = false;
            LoadError = Describe(ex) + $" (details: {ApiClient.LogPath})";
            SetStatus("Could not load data: " + LoadError);
            throw;
        }
    }

    /// <summary>Turns an exception into a short message a user can act on.</summary>
    public static string Describe(Exception ex) => ex switch
    {
        ChunkLoadException c => c.Message,
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests } =>
            "Open-Meteo is rate-limiting requests (HTTP 429). Wait a minute and press Retry; chunks already downloaded are cached.",
        HttpRequestException { StatusCode: { } code } h => $"The data service answered HTTP {(int)code}. {h.Message}",
        HttpRequestException => "No connection to the data services. Check your internet connection and press Retry.",
        OperationCanceledException => "Loading took longer than 2 minutes (see the log for which service is slow). Press Retry; downloaded chunks are kept.",
        _ => ex.Message,
    };

    private async Task<WeatherReport?> SafeWeatherAsync(GeoPoint p, CancellationToken ct)
    {
        try { return await _climateProvider.GetWeatherAsync(p, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { WeatherError = Describe(ex); return null; } // the analysis still works without it
    }

    /// <summary>Re-fetches the forecast for the current location (Weather page "Refresh").</summary>
    public async Task RefreshWeatherAsync(CancellationToken ct = default)
    {
        if (WeatherBusy) return;
        WeatherBusy = true;
        WeatherUpdated?.Invoke(this, EventArgs.Empty);
        try
        {
            Weather = await _climateProvider.GetWeatherAsync(Center, ct);
            SetStatus("Weather updated " + DateTime.Now.ToString("HH:mm"));
        }
        catch (Exception ex) { SetStatus("Weather refresh failed: " + ex.Message); }
        finally
        {
            WeatherBusy = false;
            WeatherUpdated?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SelectCrop(Crop crop)
    {
        if (SelectedCrop == crop || Site is null) return;
        SelectedCrop = crop;
        Recompute();
        CropSelected?.Invoke(this, EventArgs.Empty);
    }

    private void Recompute()
    {
        if (SelectedCrop is null || Site is null || SiteClimate is null) return;
        Forecast = Planner.Forecast(SelectedCrop, SiteClimate, Site);
        Finance = Planner.Estimate(SelectedCrop, SelectedResult?.Score ?? 0);
    }

    /// <summary>Per-cell suitability map for the 3D overlay (uses each cell's own elevation and slope).</summary>
    public double[,] CellScores(Crop crop)
    {
        var t = Terrain!; var c0 = Climate!; var rain = SiteClimate!.AnnualRainMm;
        var scores = new double[t.Size, t.Size];
        for (int r = 0; r < t.Size; r++)
            for (int c = 0; c < t.Size; c++)
            {
                var site = new SiteConditions(t[r, c], t.SlopeDeg(r, c), c0.MeanTempAt(t[r, c]), rain);
                scores[r, c] = Planner.Evaluator.Evaluate(crop, site).Score;
            }
        return scores;
    }

    /// <summary>Share of the analysed area in each suitability grade for the given crop.</summary>
    private (int Version, Crop? Crop, IReadOnlyDictionary<SuitabilityGrade, double>? Value) _coverageCache;

    public IReadOnlyDictionary<SuitabilityGrade, double> GradeCoverage(Crop crop)
    {
        if (_coverageCache.Value is not null && _coverageCache.Version == DataVersion && _coverageCache.Crop == crop)
            return _coverageCache.Value;
        var result = ComputeCoverage(crop);
        _coverageCache = (DataVersion, crop, result);
        return result;
    }

    private IReadOnlyDictionary<SuitabilityGrade, double> ComputeCoverage(Crop crop)
    {
        var scores = CellScores(crop);
        var counts = Enum.GetValues<SuitabilityGrade>().ToDictionary(g => g, _ => 0);
        int total = 0;
        foreach (double s in scores)
        {
            var g = s >= 0.80 ? SuitabilityGrade.A : s >= 0.60 ? SuitabilityGrade.B : s >= 0.40 ? SuitabilityGrade.C
                  : s >= 0.20 ? SuitabilityGrade.D : SuitabilityGrade.E;
            counts[g]++; total++;
        }
        return counts.ToDictionary(kv => kv.Key, kv => total == 0 ? 0 : kv.Value / (double)total);
    }
}
