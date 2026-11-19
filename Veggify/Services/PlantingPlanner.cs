using Veggify.Models;
using Veggify.Rules;

namespace Veggify.Services;

public sealed record MonthlyForecast(int Month, double Score, double YieldTonPerHa);

public sealed record FinancialEstimate(
    Crop Crop, double Score, double YieldTonPerHa,
    double Revenue, double Cost, double ProfitPerCycle, double ProfitPerYear, double Roi);

public sealed class PlantingPlanner
{
    public PlantingPlanner(IReadOnlyList<Crop> crops, SuitabilityEvaluator evaluator)
    {
        Crops = crops; Evaluator = evaluator;
    }

    public IReadOnlyList<Crop> Crops { get; }
    public SuitabilityEvaluator Evaluator { get; }

    public IReadOnlyList<SuitabilityResult> Rank(SiteConditions site) =>
        Crops.Select(c => Evaluator.Evaluate(c, site)).OrderByDescending(r => r.Score).ToList();

    /// <summary>Predicts suitability/yield for each possible planting month using the crop's growth window.</summary>
    public IReadOnlyList<MonthlyForecast> Forecast(Crop crop, ClimateProfile climate, SiteConditions site)
    {
        int window = Math.Clamp((int)Math.Ceiling(crop.DaysToHarvest / 30.0), 1, 12);
        var result = new List<MonthlyForecast>(12);
        for (int start = 0; start < 12; start++)
        {
            double temp = 0, rain = 0;
            for (int k = 0; k < window; k++)
            {
                var m = climate.Months[(start + k) % 12];
                temp += m.MeanTempC; rain += m.RainfallMm;
            }
            temp /= window;
            double annualisedRain = rain / window * 12;
            var s = Evaluator.Evaluate(crop, site with { MeanTempC = temp, AnnualRainMm = annualisedRain });
            result.Add(new MonthlyForecast(start + 1, s.Score, crop.EstimateYieldTon(s.Score)));
        }
        return result;
    }

    public FinancialEstimate Estimate(Crop crop, double score)
    {
        double yield = crop.EstimateYieldTon(score);
        double revenue = yield * 1000 * crop.PricePerKg;
        double profit = revenue - crop.CostPerHa;
        return new FinancialEstimate(crop, score, yield, revenue, crop.CostPerHa,
            profit, profit * crop.CyclesPerYear, crop.CostPerHa > 0 ? profit / crop.CostPerHa : 0);
    }
}
