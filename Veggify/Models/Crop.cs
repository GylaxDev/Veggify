using System.Globalization;

namespace Veggify.Models;

/// <summary>Trapezoidal tolerance: 0 outside [AbsMin, AbsMax], 1 inside [OptMin, OptMax], linear between.</summary>
public readonly record struct Tolerance(double AbsMin, double OptMin, double OptMax, double AbsMax)
{
    public double Score(double v)
    {
        if (v < AbsMin || v > AbsMax) return 0;
        if (v >= OptMin && v <= OptMax) return 1;
        return v < OptMin ? (v - AbsMin) / (OptMin - AbsMin) : (AbsMax - v) / (AbsMax - OptMax);
    }

    public string Describe(string unit)
    {
        string F(double d) => d.ToString("0.#", CultureInfo.InvariantCulture);
        return $"{F(AbsMin)}-{F(AbsMax)} {unit} (optimal {F(OptMin)}-{F(OptMax)})";
    }
}

public sealed record CropProfile(
    string Name, string LocalName,
    Tolerance Elevation, Tolerance Temperature, Tolerance Rainfall,
    double MaxSlopeDeg, int DaysToHarvest,
    double YieldTonPerHa, double PricePerKg, double CostPerHa);

/// <summary>Abstract base: shared agronomic data + overridable behaviour (polymorphism).</summary>
public abstract class Crop
{
    private readonly CropProfile _p;
    protected Crop(CropProfile profile) => _p = profile;

    public string Name => _p.Name;
    public string LocalName => _p.LocalName;
    public Tolerance Elevation => _p.Elevation;
    public Tolerance Temperature => _p.Temperature;
    public Tolerance Rainfall => _p.Rainfall;
    public double MaxSlopeDeg => _p.MaxSlopeDeg;
    public int DaysToHarvest => _p.DaysToHarvest;
    public double PotentialYieldTonPerHa => _p.YieldTonPerHa;
    public double PricePerKg => _p.PricePerKg;
    public double CostPerHa => _p.CostPerHa;

    public abstract string Category { get; }

    public virtual int CyclesPerYear => (int)Math.Clamp(Math.Floor(330.0 / DaysToHarvest), 1, 3);

    public virtual double SlopeScore(double slopeDeg)
    {
        if (slopeDeg <= MaxSlopeDeg) return 1;
        if (slopeDeg >= MaxSlopeDeg * 2) return 0;
        return 1 - (slopeDeg - MaxSlopeDeg) / MaxSlopeDeg;
    }

    public virtual double EstimateYieldTon(double suitability) =>
        PotentialYieldTonPerHa * Math.Pow(Math.Clamp(suitability, 0, 1), 1.3);

    public override string ToString() => Name;
}

public sealed class VegetableCrop(CropProfile p) : Crop(p)
{
    public override string Category => "Vegetable";
}

public sealed class CerealCrop(CropProfile p) : Crop(p)
{
    public override string Category => "Cereal";
    public override int CyclesPerYear => Math.Min(base.CyclesPerYear, 2);

    // Paddy / field cereals need near-flat or terraced land: stricter slope tolerance.
    public override double SlopeScore(double slopeDeg)
    {
        if (slopeDeg <= MaxSlopeDeg) return 1;
        if (slopeDeg >= MaxSlopeDeg * 1.5) return 0;
        return 1 - (slopeDeg - MaxSlopeDeg) / (MaxSlopeDeg * 0.5);
    }
}

public sealed class PlantationCrop(CropProfile p) : Crop(p)
{
    public override string Category => "Plantation";
    public override int CyclesPerYear => 1; // perennial: one harvest season per year
    public override double EstimateYieldTon(double suitability) => base.EstimateYieldTon(suitability) * 0.9;
}
