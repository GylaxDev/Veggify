using System.Collections.ObjectModel;
using System.Text.Json;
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
        InventoryStore = new InventoryDatabase(InventoryDatabase.DefaultPath);

        // start where the user left off (or at their chosen default place), with their terrain defaults
        var start = (cfg.RememberLastPlace ? cfg.LastPlace : null) ?? cfg.DefaultPlace;
        if (start is not null) { Center = start.Point; LocationName = start.Name; }
        TerrainOptions = new TerrainOptions(cfg.CellMeters, cfg.ChunksPerSide).Normalize();
    }

    public event EventHandler? Updated;           // data analisis baru tersedia
    public event EventHandler? StatusChanged;     // teks status berubah
    public event EventHandler? CropSelected;      // tanaman terpilih berubah
    public event EventHandler? WeatherUpdated;    // prakiraan cuaca diperbarui
    public event EventHandler<ChunkProgress>? ChunkProgressed; // progres per-chunk
    public event EventHandler? HistoryUpdated;    // riwayat analisis diperbarui
    public event EventHandler? ProfileUpdated;    // profil pengguna diperbarui

    public PlantingPlanner Planner { get; }
    public InventoryDatabase InventoryStore { get; }
    public ChunkManager Chunks => _terrainProvider.Chunks;

    public GeoPoint Center { get; private set; } = Presets.All[0].Point;
    public string LocationName { get; private set; } = Presets.All[0].Name;
    public TerrainOptions TerrainOptions { get; private set; } = new();
    public double SideKm => TerrainOptions.SideKm;
    public string Status { get; private set; } = "Siap.";
    public int DataVersion { get; private set; }
    public bool WeatherBusy { get; private set; }
    public long? LastSavedAnalysisId { get; private set; }

    public void NotifyProfileUpdated() => ProfileUpdated?.Invoke(this, EventArgs.Empty);
    public void NotifyHistoryUpdated() => HistoryUpdated?.Invoke(this, EventArgs.Empty);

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
        try { await AnalyzeAsync(Center, LocationName, TerrainOptions, saveToHistory: false); }
        catch { /* AnalyzeAsync sudah mencatat LoadError/Status untuk UI */ }
    }

    /// <summary>Menjalankan ulang analisis terakhir. Chunk yang sudah dimuat tersimpan di cache.</summary>
    public async Task RetryAsync()
    {
        if (IsLoading) return;
        try { await AnalyzeAsync(Center, LocationName, TerrainOptions, saveToHistory: false); }
        catch { }
    }

    public Task<GeocodeResult?> SearchAsync(string query) => _geocoder.SearchAsync(query);

    public async Task AnalyzeAsync(GeoPoint center, string label, TerrainOptions options,
                                   IProgress<string>? progress = null, CancellationToken ct = default,
                                   string? title = null, string? category = null, string? notes = null, bool saveToHistory = true)
    {
        options = options.Normalize();
        // Batas waktu 2 menit agar tidak menunggu tanpa batas. Chunk yang sudah diunduh tetap tersimpan di cache.
        var outer = ct;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        timeoutCts.CancelAfter(TimeSpan.FromMinutes(2));
        ct = timeoutCts.Token;
        ApiClient.Report($"--- analysis start: {center} ---");
        IsLoading = true; LoadError = null; _progressLive = true;
        void Say(string m) { if (!_progressLive) return; progress?.Report(m); SetStatus(m); }
        var notices = new Progress<string>(m => Say(m));
        ApiClient.Notice = m => ((IProgress<string>)notices).Report(m);
        SetStatus($"Memuat {options.Chunks} chunk medan (sel {options.CellMeters} m, area {options.SideKm:0.#} km)...");

        try
        {
            var climateTask = _climateProvider.GetAnnualProfileAsync(center, ct);
            var weatherTask = SafeWeatherAsync(center, ct);

            var chunkProgress = new Progress<ChunkProgress>(p =>
            {
                ChunkProgressed?.Invoke(this, p);
                if (p.State is ChunkState.FromCache or ChunkState.Downloaded or ChunkState.Failed)
                    Say($"Chunk medan {p.Done}/{p.Total}" + (p.Failed > 0 ? $" ({p.Failed} gagal)" : "") + "...");
            });
            var terrainTask = _terrainProvider.GetTerrainAsync(center, options, chunkProgress, ct);

            var weather = await weatherTask;
            if (weather is not null) { Weather = weather; WeatherError = null; WeatherUpdated?.Invoke(this, EventArgs.Empty); }

            var terrain = await terrainTask;
            Say("Mengambil riwayat iklim...");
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

            var map = terrain.Chunks;
            int est = map?.EstimatedCount ?? 0;

            if (saveToHistory)
            {
                await TrySaveHistoryAsync(title, category, notes, est > 0 ? "Parsial" : "Selesai");
            }

            _progressLive = false;
            SetStatus(est > 0
                ? $"Berhasil memuat {(map?.Placements.Count ?? 0) - est} dari {map?.Placements.Count} chunk; {est} diperkirakan. Tekan Coba Lagi untuk melengkapi."
                : $"Analisis selesai: {map?.Placements.Count ?? 0} chunk ({map?.CachedCount ?? 0} dari cache).");
            IsLoading = false;
            Updated?.Invoke(this, EventArgs.Empty);
            WeatherUpdated?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException) when (outer.IsCancellationRequested)
        {
            _progressLive = false; IsLoading = false;
            SetStatus("Dibatalkan.");
            throw;
        }
        catch (Exception ex)
        {
            _progressLive = false; IsLoading = false;
            LoadError = Describe(ex) + $" (detail: {ApiClient.LogPath})";
            SetStatus("Gagal memuat data: " + LoadError);
            throw;
        }
    }

    private async Task TrySaveHistoryAsync(string? title, string? category, string? notes, string status)
    {
        if (Terrain is null || SiteClimate is null || SelectedCrop is null || Ranking.Count == 0) return;
        try
        {
            var t = Terrain;
            var cl = SiteClimate;
            var best = Ranking[0];
            var map = t.Chunks;
            var landSnap = new LandSnapshot(
                t.SideKm, (int)Math.Round(t.CellMeters), t.MinElevation, t.MeanElevation, t.MaxElevation,
                t.MeanSlopeDeg, ClimateProfile.ZoneOf(t.MeanElevation).ToString(),
                map?.Placements.Count ?? 0, map?.CachedCount ?? 0, map?.EstimatedCount ?? 0);
            var climSnap = new ClimateSnapshot(
                cl.TypeLabel, cl.MeanTempC, cl.AnnualRainMm, cl.DryMonths,
                cl.AnnualEt0Mm, cl.AridityIndex,
                cl.HasDetail ? $"{Fmt.MonthShort(cl.WarmestMonth.Month)} {cl.WarmestMonth.MeanTempC:0.0} °C" : "-",
                cl.HasDetail ? $"{Fmt.MonthShort(cl.CoolestMonth.Month)} {cl.CoolestMonth.MeanTempC:0.0} °C" : "-",
                Fmt.MonthShort(cl.WettestMonth.Month), Fmt.MonthShort(cl.DriestMonth.Month));
            WeatherSnapshot? wSnap = null;
            if (Weather is { } w)
            {
                var c = w.Current;
                wSnap = new WeatherSnapshot(
                    c.Time, w.Description, c.TempC, c.ApparentC, c.HumidityPct, c.WindKmh, Compass.Name(c.WindDirDeg),
                    WeatherInsights.Rain7(w), WeatherInsights.Et07(w), WeatherInsights.WaterBalance7(w), WeatherInsights.Gdd7(w));
            }
            var rankSnap = Ranking.Select(r => new CropRankSnapshot(
                r.Crop.Name, r.Crop.LocalName, r.Grade.ToString(), r.Score, r.GradeMeaning, r.LimitingFactor.RuleName)).ToList();
            var fcSnap = Forecast.Select(f => new ForecastSnapshot(f.Month, f.Score, f.YieldTonPerHa)).ToList();
            var finSnap = Finance is { } fin
                ? new FinanceSnapshot(fin.Crop.Name, fin.Crop.DaysToHarvest, fin.Crop.CyclesPerYear, fin.YieldTonPerHa, fin.Revenue, fin.Cost, fin.ProfitPerCycle, fin.ProfitPerYear, fin.Roi)
                : null;
            var snap = new AnalysisSnapshot(landSnap, climSnap, wSnap, rankSnap, fcSnap, finSnap);
            string json = JsonSerializer.Serialize(snap, AnalysisRecord.SnapshotJsonOptions);

            string cleanTitle = string.IsNullOrWhiteSpace(title) ? $"Analisis {LocationName}" : title.Trim();
            if (cleanTitle.Length > 150) cleanTitle = cleanTitle[..150];
            string cleanCat = string.IsNullOrWhiteSpace(category) ? AnalysisRecord.Categories[0] : category.Trim();

            var record = new AnalysisRecord
            {
                Title = cleanTitle,
                Category = cleanCat,
                Status = status,
                LocationName = LocationName,
                Latitude = Center.Latitude,
                Longitude = Center.Longitude,
                CellMeters = TerrainOptions.CellMeters,
                ChunksPerSide = TerrainOptions.ChunksPerSide,
                BestCropName = best.Crop.LocalName is { Length: > 0 } ? $"{best.Crop.Name} ({best.Crop.LocalName})" : best.Crop.Name,
                BestCropGrade = best.Grade.ToString(),
                BestCropScore = best.Score,
                MeanElevation = t.MeanElevation,
                MeanTempC = cl.MeanTempC,
                AnnualRainMm = cl.AnnualRainMm,
                EstimatedProfitPerYear = Finance?.ProfitPerYear ?? 0,
                Notes = (notes ?? "").Trim(),
                SummaryJson = json,
            };
            LastSavedAnalysisId = await InventoryStore.AddAnalysisAsync(record);
            HistoryUpdated?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            ApiClient.Report("Gagal menyimpan riwayat analisis: " + ex.Message);
        }
    }

    /// <summary>Mengubah exception menjadi pesan ringkas yang dapat ditindaklanjuti pengguna.</summary>
    public static string Describe(Exception ex) => ex switch
    {
        ChunkLoadException c => c.Message,
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests } =>
            "Open-Meteo membatasi permintaan (HTTP 429). Tunggu sebentar lalu tekan Coba Lagi; chunk yang sudah diunduh tetap tersimpan.",
        HttpRequestException { StatusCode: { } code } h => $"Layanan data merespons HTTP {(int)code}. {h.Message}",
        HttpRequestException => "Tidak ada koneksi ke layanan data. Periksa koneksi internet Anda lalu tekan Coba Lagi.",
        OperationCanceledException => "Waktu pemuatan melebihi 2 menit (lihat log untuk layanan yang lambat). Tekan Coba Lagi; chunk yang sudah diunduh tetap tersimpan.",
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
            SetStatus("Cuaca diperbarui " + DateTime.Now.ToString("HH:mm"));
        }
        catch (Exception ex) { SetStatus("Gagal memperbarui cuaca: " + ex.Message); }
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
