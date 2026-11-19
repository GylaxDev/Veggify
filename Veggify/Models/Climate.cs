namespace Veggify.Models;

public enum ClimateType { TropicalRainforest, TropicalMonsoon, TropicalSavanna }
public enum AltitudeZone { Lowland, Midland, Highland }

/// <summary>Monthly normal. Optional fields are NaN when the archive did not provide them.</summary>
public sealed record MonthlyClimate(
    int Month, double MeanTempC, double RainfallMm,
    double MaxTempC = double.NaN, double MinTempC = double.NaN,
    double Et0Mm = double.NaN, double RainyDays = double.NaN, double SolarMJm2 = double.NaN, double WindMaxKmh = double.NaN);

/// <summary>Twelve-month climate normal for one point (index 0 = January).</summary>
public sealed class ClimateProfile
{
    public const double LapseRateCPerM = 0.0065;

    public ClimateProfile(IReadOnlyList<MonthlyClimate> months, double referenceElevationM)
    {
        if (months.Count != 12) throw new ArgumentException("Exactly 12 months required.", nameof(months));
        Months = months;
        ReferenceElevationM = referenceElevationM;
    }

    public IReadOnlyList<MonthlyClimate> Months { get; }
    public double ReferenceElevationM { get; }
    public double MeanTempC => Months.Average(m => m.MeanTempC);
    public double AnnualRainMm => Months.Sum(m => m.RainfallMm);
    public int DryMonths => Months.Count(m => m.RainfallMm < 60);

    public bool HasDetail => Months.All(m => !double.IsNaN(m.MaxTempC) && !double.IsNaN(m.MinTempC));
    public bool HasEt0 => Months.All(m => !double.IsNaN(m.Et0Mm));
    public double AnnualEt0Mm => HasEt0 ? Months.Sum(m => m.Et0Mm) : double.NaN;
    /// <summary>Annual rainfall divided by reference evapotranspiration (&gt;1 humid, &lt;0.65 dry).</summary>
    public double AridityIndex => HasEt0 && AnnualEt0Mm > 0 ? AnnualRainMm / AnnualEt0Mm : double.NaN;
    public double AnnualRainyDays => Months.All(m => !double.IsNaN(m.RainyDays)) ? Months.Sum(m => m.RainyDays) : double.NaN;
    public MonthlyClimate WettestMonth => Months.MaxBy(m => m.RainfallMm)!;
    public MonthlyClimate DriestMonth => Months.MinBy(m => m.RainfallMm)!;
    public MonthlyClimate WarmestMonth => Months.MaxBy(m => m.MeanTempC)!;
    public MonthlyClimate CoolestMonth => Months.MinBy(m => m.MeanTempC)!;

    /// <summary>Simplified Koppen tropical class from the number of dry months (&lt;60 mm).</summary>
    public ClimateType Type => DryMonths switch
    {
        0 => ClimateType.TropicalRainforest,
        <= 3 => ClimateType.TropicalMonsoon,
        _ => ClimateType.TropicalSavanna,
    };

    public string TypeLabel => Type switch
    {
        ClimateType.TropicalRainforest => "Tropical rainforest (Af)",
        ClimateType.TropicalMonsoon => "Tropical monsoon (Am)",
        _ => "Tropical savanna (Aw)",
    };

    public double MeanTempAt(double elevationM) =>
        MeanTempC - (elevationM - ReferenceElevationM) * LapseRateCPerM;

    /// <summary>Returns a new profile re-projected to another elevation with the standard lapse rate.</summary>
    public ClimateProfile AdjustTo(double elevationM)
    {
        double delta = (elevationM - ReferenceElevationM) * LapseRateCPerM;
        var months = Months.Select(m => m with
        {
            MeanTempC = m.MeanTempC - delta,
            MaxTempC = m.MaxTempC - delta,   // NaN stays NaN
            MinTempC = m.MinTempC - delta,
        }).ToList();
        return new ClimateProfile(months, elevationM);
    }

    public static AltitudeZone ZoneOf(double elevationM) =>
        elevationM < 700 ? AltitudeZone.Lowland : elevationM < 1500 ? AltitudeZone.Midland : AltitudeZone.Highland;
}
