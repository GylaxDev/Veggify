using Veggify.Models;

namespace Veggify.Rules;

public sealed record SiteConditions(double ElevationM, double SlopeDeg, double MeanTempC, double AnnualRainMm);
public sealed record RuleOutcome(string RuleName, double Score, double Weight);

/// <summary>Strategy interface: each rule scores one environmental factor 0..1.</summary>
public interface ISuitabilityRule
{
    string Name { get; }
    double Weight { get; }
    RuleOutcome Evaluate(Crop crop, SiteConditions site);
}

/// <summary>Template-method base for range-based rules.</summary>
public abstract class RangeRule : ISuitabilityRule
{
    public abstract string Name { get; }
    public abstract double Weight { get; }
    protected abstract Tolerance ToleranceOf(Crop crop);
    protected abstract double ValueOf(SiteConditions site);

    public RuleOutcome Evaluate(Crop crop, SiteConditions site) =>
        new(Name, ToleranceOf(crop).Score(ValueOf(site)), Weight);
}

public sealed class ElevationRule : RangeRule
{
    public override string Name => "Elevation";
    public override double Weight => 0.25;
    protected override Tolerance ToleranceOf(Crop c) => c.Elevation;
    protected override double ValueOf(SiteConditions s) => s.ElevationM;
}

public sealed class TemperatureRule : RangeRule
{
    public override string Name => "Temperature";
    public override double Weight => 0.35;
    protected override Tolerance ToleranceOf(Crop c) => c.Temperature;
    protected override double ValueOf(SiteConditions s) => s.MeanTempC;
}

public sealed class RainfallRule : RangeRule
{
    public override string Name => "Rainfall";
    public override double Weight => 0.25;
    protected override Tolerance ToleranceOf(Crop c) => c.Rainfall;
    protected override double ValueOf(SiteConditions s) => s.AnnualRainMm;
}

public sealed class SlopeRule : ISuitabilityRule
{
    public string Name => "Slope";
    public double Weight => 0.15;
    public RuleOutcome Evaluate(Crop crop, SiteConditions site) => new(Name, crop.SlopeScore(site.SlopeDeg), Weight);
}
