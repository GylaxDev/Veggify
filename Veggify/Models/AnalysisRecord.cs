using System.Text.Json;
using System.Text.Json.Serialization;

namespace Veggify.Models;

/// <summary>Rekaman riwayat analisis lahan, iklim, dan kecocokan tanaman yang tersimpan persisten di SQLite.</summary>
public sealed class AnalysisRecord
{
    public static readonly string[] Categories =
    {
        "Analisis Lahan & Tanaman",
        "Evaluasi Kesesuaian",
        "Survei Lokasi Baru",
        "Pemantauan Berkala",
    };

    public static readonly string[] Statuses = { "Selesai", "Parsial", "Gagal" };

    public long Id { get; init; }
    public string Title { get; init; } = "";
    public string Category { get; init; } = Categories[0];
    public string Status { get; init; } = Statuses[0];
    public string LocationName { get; init; } = "";
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public int CellMeters { get; init; } = 200;
    public int ChunksPerSide { get; init; } = 3;
    public string BestCropName { get; init; } = "";
    public string BestCropGrade { get; init; } = "";
    public double BestCropScore { get; init; }
    public double MeanElevation { get; init; }
    public double MeanTempC { get; init; }
    public double AnnualRainMm { get; init; }
    public double EstimatedProfitPerYear { get; init; }
    public string Notes { get; init; } = "";
    public string SummaryJson { get; init; } = "";
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }

    public string DateText => CreatedAt.ToString("dd MMM yyyy HH:mm");
    public string Subtitle => $"{LocationName} · {Category}";
    public string CropSummary => string.IsNullOrWhiteSpace(BestCropName)
        ? "Tidak ada data tanaman"
        : $"{BestCropName} (Grade {BestCropGrade} · {BestCropScore:P0})";
    public string ProfitText => Fmt.Money(EstimatedProfitPerYear);
    public string CoordsText => $"{Latitude:0.####}, {Longitude:0.####}";

    public static readonly JsonSerializerOptions SnapshotJsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public AnalysisSnapshot? TryParseSnapshot()
    {
        if (string.IsNullOrWhiteSpace(SummaryJson)) return null;
        try { return JsonSerializer.Deserialize<AnalysisSnapshot>(SummaryJson, SnapshotJsonOptions); }
        catch { return null; }
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Title)) errors.Add("Judul analisis wajib diisi.");
        else if (Title.Trim().Length > 150) errors.Add("Judul analisis maksimal 150 karakter.");
        if (string.IsNullOrWhiteSpace(LocationName)) errors.Add("Nama lokasi wajib diisi.");
        if (string.IsNullOrWhiteSpace(Category)) errors.Add("Kategori analisis wajib diisi.");
        return errors;
    }
}

public sealed record AnalysisSnapshot(
    LandSnapshot? Land,
    ClimateSnapshot? Climate,
    WeatherSnapshot? Weather,
    IReadOnlyList<CropRankSnapshot> Ranking,
    IReadOnlyList<ForecastSnapshot> Forecast,
    FinanceSnapshot? Finance);

public sealed record LandSnapshot(
    double SideKm,
    int CellMeters,
    double MinElevation,
    double MeanElevation,
    double MaxElevation,
    double MeanSlopeDeg,
    string AltitudeZone,
    int TotalChunks,
    int CachedChunks,
    int EstimatedChunks);

public sealed record ClimateSnapshot(
    string TypeLabel,
    double MeanTempC,
    double AnnualRainMm,
    int DryMonths,
    double AnnualEt0Mm,
    double AridityIndex,
    string WarmestMonth,
    string CoolestMonth,
    string WettestMonth,
    string DriestMonth);

public sealed record WeatherSnapshot(
    DateTime ObservedAt,
    string Description,
    double TempC,
    double ApparentC,
    double HumidityPct,
    double WindKmh,
    string WindDir,
    double Rain7Mm,
    double Et07Mm,
    double WaterBalance7Mm,
    double Gdd7);

public sealed record CropRankSnapshot(
    string CropName,
    string LocalName,
    string Grade,
    double Score,
    string GradeMeaning,
    string LimitingFactor);

public sealed record ForecastSnapshot(
    int Month,
    double Score,
    double YieldTonPerHa);

public sealed record FinanceSnapshot(
    string CropName,
    int DaysToHarvest,
    int CyclesPerYear,
    double YieldTonPerHa,
    double RevenuePerCycle,
    double CostPerCycle,
    double ProfitPerCycle,
    double ProfitPerYear,
    double Roi);

/// <summary>Filter pencarian riwayat analisis. Tanggal berdasarkan hari kalender lokal (inklusif).</summary>
public sealed record AnalysisFilter(string? Search = null, string? Category = null, string? Status = null, DateTime? From = null, DateTime? To = null);

/// <summary>Ringkasan statistik nyata dari database SQLite untuk halaman Beranda.</summary>
public sealed record DashboardStats(
    int TotalAnalyses,
    int CompletedAnalyses,
    int TotalInventoryItems,
    double TotalInventoryValue,
    int LowStockCount);
