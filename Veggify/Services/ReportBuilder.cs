using System.Text;
using Veggify.Models;
using Veggify.ViewModels;

namespace Veggify.Services;

public sealed class ReportBuilder
{
    public string Build(PlanningSession s)
    {
        if (s.Terrain is null || s.SiteClimate is null || s.Site is null || s.SelectedCrop is null)
            return "No analysis yet. Open the Plants page and press \"Analyze terrain\".";

        var sb = new StringBuilder();
        sb.AppendLine("VEGGIFY - PLANTING PLAN REPORT");
        sb.AppendLine(new string('=', 60));
        sb.AppendLine($"Generated : {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"Location  : {s.LocationName} ({s.Center})");
        sb.AppendLine($"Area      : {s.Terrain.SideKm:0.#} km x {s.Terrain.SideKm:0.#} km ({s.Terrain.CellMeters:0} m cells)");
        if (s.Terrain.Chunks is { } map)
            sb.AppendLine($"Chunks    : {map.Placements.Count} ({map.ChunksX}x{map.ChunksY}), {map.CachedCount} served from cache");
        sb.AppendLine();
        sb.AppendLine("TERRAIN");
        sb.AppendLine($"  Elevation min/mean/max : {s.Terrain.MinElevation:0} / {s.Terrain.MeanElevation:0} / {s.Terrain.MaxElevation:0} m");
        sb.AppendLine($"  Mean slope             : {s.Terrain.MeanSlopeDeg:0.0} deg");
        sb.AppendLine($"  Altitude zone          : {ClimateProfile.ZoneOf(s.Terrain.MeanElevation)}");
        sb.AppendLine();
        sb.AppendLine("CLIMATE (lapse-rate adjusted to mean elevation)");
        sb.AppendLine($"  Type         : {s.SiteClimate.TypeLabel}");
        sb.AppendLine($"  Mean temp    : {s.SiteClimate.MeanTempC:0.0} C");
        sb.AppendLine($"  Annual rain  : {s.SiteClimate.AnnualRainMm:N0} mm ({s.SiteClimate.DryMonths} dry months)");
        if (!double.IsNaN(s.SiteClimate.AnnualEt0Mm))
            sb.AppendLine($"  Annual ET0   : {s.SiteClimate.AnnualEt0Mm:N0} mm (rain / ET0 = {s.SiteClimate.AridityIndex:0.00})");
        if (s.SiteClimate.HasDetail)
            sb.AppendLine($"  Warmest/cool : {Fmt.MonthShort(s.SiteClimate.WarmestMonth.Month)} {s.SiteClimate.WarmestMonth.MeanTempC:0.0} C / {Fmt.MonthShort(s.SiteClimate.CoolestMonth.Month)} {s.SiteClimate.CoolestMonth.MeanTempC:0.0} C");
        sb.AppendLine($"  Wettest/dry  : {Fmt.MonthShort(s.SiteClimate.WettestMonth.Month)} / {Fmt.MonthShort(s.SiteClimate.DriestMonth.Month)}");
        if (s.Weather is { } w)
        {
            var c = w.Current;
            sb.AppendLine();
            sb.AppendLine($"WEATHER NOW (Open-Meteo, {c.Time:yyyy-MM-dd HH:mm})");
            sb.AppendLine($"  {w.Description}, {Num.F(c.TempC, "0.0")} C (feels like {Num.F(c.ApparentC, "0.0")} C), humidity {Num.F(c.HumidityPct)} %");
            sb.AppendLine($"  Wind {Num.F(c.WindKmh)} km/h from {Compass.Name(c.WindDirDeg)} (gusts {Num.F(c.GustKmh)}), pressure {Num.F(c.PressureMslHpa)} hPa, cloud {c.CloudPct} %");
            if (w.NowHour is { } h)
                sb.AppendLine($"  UV {Num.F(h.Uv, "0.0")}, soil 0 cm {Num.F(h.SoilTemp0, "0.0")} C, root-zone moisture {Num.F(WeatherInsights.RootZoneMoisture(h), "0.00")} m3/m3, VPD {Num.F(h.VpdKpa, "0.00")} kPa");
            sb.AppendLine($"  7 days: rain {WeatherInsights.Rain7(w):0} mm, ET0 {WeatherInsights.Et07(w):0} mm, balance {WeatherInsights.WaterBalance7(w):+0;-0} mm, GDD {WeatherInsights.Gdd7(w):0}");
            foreach (var d in w.Daily)
                sb.AppendLine($"  {d.Date:ddd dd MMM}  {Num.F(d.TMax)}/{Num.F(d.TMin)} C  rain {Num.F(d.PrecipMm, "0.#")} mm ({Num.F(d.PrecipProbMax)} %)  wind {Num.F(d.WindMaxKmh)} km/h  UV {Num.F(d.UvMax)}");
            sb.AppendLine("  Advisories:");
            foreach (var a in WeatherInsights.Build(w, s.SiteClimate)) sb.AppendLine($"   - [{a.Level}] {a.Title}: {a.Detail}");
        }
        sb.AppendLine();
        sb.AppendLine("CROP RANKING");
        int i = 1;
        foreach (var r in s.Ranking)
            sb.AppendLine($"  {i++,2}. {r.Crop.Name,-16} grade {r.Grade}  score {r.Score:P0}  ({r.GradeMeaning}; limited by {r.LimitingFactor.RuleName})");
        sb.AppendLine();
        sb.AppendLine($"PLANTING FORECAST - {s.SelectedCrop.Name}");
        foreach (var f in s.Forecast)
            sb.AppendLine($"  {Fmt.MonthShort(f.Month)}  score {f.Score:P0}  yield {f.YieldTonPerHa:0.0} t/ha");
        if (s.Finance is { } fin)
        {
            sb.AppendLine();
            sb.AppendLine($"FINANCE (1 ha, {fin.Crop.CyclesPerYear} cycle(s)/year)");
            sb.AppendLine($"  Revenue/cycle : {Fmt.Money(fin.Revenue)}");
            sb.AppendLine($"  Cost/cycle    : {Fmt.Money(fin.Cost)}");
            sb.AppendLine($"  Profit/cycle  : {Fmt.Money(fin.ProfitPerCycle)}");
            sb.AppendLine($"  Profit/year   : {Fmt.Money(fin.ProfitPerYear)}  (ROI {fin.Roi:P0} per cycle)");
        }
        return sb.ToString();
    }
}
