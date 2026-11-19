using Veggify.Models;

namespace Veggify.Services;

public enum AdvisoryLevel { Good, Info, Caution, Warning }

public sealed record Advisory(string Title, string Detail, AdvisoryLevel Level, string Icon);
public sealed record TimeWindow(DateTime From, DateTime To)
{
    public string Describe() =>
        From.Date == To.Date ? $"{From:ddd HH:mm}–{To:HH:mm}" : $"{From:ddd HH:mm} – {To:ddd HH:mm}";
}

/// <summary>Turns raw weather variables into farm-oriented decisions (pure functions, unit-testable).</summary>
public static class WeatherInsights
{
    // ---------- soil ----------
    public static string MoistureLabel(double vv) => double.IsNaN(vv) ? "–" : vv switch
    {
        < 0.15 => "Very dry",
        < 0.25 => "Dry",
        < 0.38 => "Moist",
        < 0.45 => "Wet",
        _ => "Saturated",
    };

    /// <summary>Root-zone proxy: mean of the 3–9 cm and 9–27 cm layers.</summary>
    public static double RootZoneMoisture(HourlyPoint h)
    {
        var v = new[] { h.SoilMoist3, h.SoilMoist9 }.Where(x => !double.IsNaN(x)).ToList();
        return v.Count == 0 ? double.NaN : v.Average();
    }

    // ---------- 7-day aggregates ----------
    public static double Gdd7(WeatherReport r, double baseC = 10) => r.Daily.Sum(d => double.IsNaN(d.TMax) ? 0 : d.Gdd(baseC));
    public static double Rain7(WeatherReport r) => r.Daily.Sum(d => double.IsNaN(d.PrecipMm) ? 0 : d.PrecipMm);
    public static double Et07(WeatherReport r) => r.Daily.Sum(d => double.IsNaN(d.Et0Mm) ? 0 : d.Et0Mm);
    /// <summary>Rain minus reference evapotranspiration over the forecast week (mm); negative = water deficit.</summary>
    public static double WaterBalance7(WeatherReport r) => Rain7(r) - Et07(r);

    // ---------- spray windows ----------
    /// <summary>Daylight hours with calm wind, no rain and moderate heat, merged into consecutive windows.</summary>
    public static IReadOnlyList<TimeWindow> SprayWindows(WeatherReport r, int hoursAhead = 48)
    {
        var windows = new List<TimeWindow>();
        DateTime? start = null, prev = null;
        foreach (var h in r.NextHours(hoursAhead))
        {
            bool day = h.Time.Hour is >= 6 and <= 17;
            bool ok = day && h.WindKmh <= 12 && (double.IsNaN(h.GustKmh) || h.GustKmh <= 25) &&
                      (double.IsNaN(h.PrecipProbPct) || h.PrecipProbPct <= 30) &&
                      (double.IsNaN(h.PrecipMm) || h.PrecipMm < 0.1) && (double.IsNaN(h.TempC) || h.TempC <= 32);
            if (ok)
            {
                start ??= h.Time;
                prev = h.Time;
            }
            else if (start is not null)
            {
                windows.Add(new TimeWindow(start.Value, prev!.Value.AddHours(1)));
                start = null;
            }
        }
        if (start is not null) windows.Add(new TimeWindow(start.Value, prev!.Value.AddHours(1)));
        return windows.Where(w => (w.To - w.From).TotalHours >= 2).ToList();
    }

    // ---------- advisories ----------
    public static IReadOnlyList<Advisory> Build(WeatherReport r, ClimateProfile? climate = null)
    {
        var list = new List<Advisory>();
        var cur = r.Current; var now = r.NowHour; var today = r.Today;
        var next24 = r.NextHours(24);

        // Spraying
        var windows = SprayWindows(r);
        list.Add(windows.Count > 0
            ? new Advisory("Spraying window", $"Next calm, dry window: {windows[0].Describe()} (wind ≤ 12 km/h, rain chance ≤ 30 %).", AdvisoryLevel.Good, "🧪")
            : new Advisory("Spraying window", "No calm, dry daylight window of 2 h or more in the next 48 h; delay pesticide or foliar feeding.", AdvisoryLevel.Caution, "🧪"));

        // Irrigation / soil water
        if (now is not null)
        {
            double rz = RootZoneMoisture(now);
            double rainSoon = next24.Sum(h => double.IsNaN(h.PrecipMm) ? 0 : h.PrecipMm);
            if (!double.IsNaN(rz))
            {
                if (rz < 0.25 && rainSoon < 5)
                    list.Add(new Advisory("Irrigation", $"Root-zone moisture is {rz:0.00} m³/m³ ({MoistureLabel(rz).ToLowerInvariant()}) with little rain expected; irrigate within 24 h.", AdvisoryLevel.Warning, "💧"));
                else if (rz < 0.25)
                    list.Add(new Advisory("Irrigation", $"Soil is {MoistureLabel(rz).ToLowerInvariant()} but {rainSoon:0} mm of rain is forecast in 24 h; hold irrigation.", AdvisoryLevel.Info, "💧"));
                else if (rz > 0.45)
                    list.Add(new Advisory("Drainage", $"Soil is saturated ({rz:0.00} m³/m³); avoid irrigation and check drainage channels.", AdvisoryLevel.Caution, "💧"));
                else
                    list.Add(new Advisory("Irrigation", $"Root-zone moisture {rz:0.00} m³/m³ ({MoistureLabel(rz).ToLowerInvariant()}); no irrigation needed now.", AdvisoryLevel.Good, "💧"));
            }
        }

        // Water balance
        double wb = WaterBalance7(r);
        if (Et07(r) > 0)
        {
            list.Add(wb < -15
                ? new Advisory("Weekly water balance", $"Rain {Rain7(r):0} mm vs. ET₀ {Et07(r):0} mm: deficit of {-wb:0} mm. Plan supplementary irrigation.", AdvisoryLevel.Caution, "⚖️")
                : wb > 60
                    ? new Advisory("Weekly water balance", $"Rain {Rain7(r):0} mm vs. ET₀ {Et07(r):0} mm: surplus of {wb:0} mm. Watch waterlogging on flat plots.", AdvisoryLevel.Caution, "⚖️")
                    : new Advisory("Weekly water balance", $"Rain {Rain7(r):0} mm vs. ET₀ {Et07(r):0} mm: roughly balanced ({wb:+0;-0} mm).", AdvisoryLevel.Good, "⚖️"));
        }

        // Fungal disease pressure: warm + humid for many hours
        if (next24.Count > 0)
        {
            int humidHours = next24.Count(h => h.HumidityPct >= 90 && h.TempC is >= 18 and <= 30);
            var rhs = next24.Select(h => h.HumidityPct).Where(x => !double.IsNaN(x)).ToList();
            double meanRh = rhs.Count > 0 ? rhs.Average() : double.NaN;
            if (humidHours >= 8)
                list.Add(new Advisory("Disease pressure", $"{humidHours} of the next 24 h are warm and ≥ 90 % humid: high risk of blight and leaf fungus. Scout fields and consider protectant spray.", AdvisoryLevel.Warning, "🍄"));
            else if (humidHours >= 4 || meanRh >= 85)
                list.Add(new Advisory("Disease pressure", $"Leaf wetness likely ({humidHours} humid hours, mean RH {meanRh:0} %). Moderate fungal risk.", AdvisoryLevel.Caution, "🍄"));
            else
                list.Add(new Advisory("Disease pressure", "Low leaf-wetness period expected; fungal risk is low.", AdvisoryLevel.Good, "🍄"));
        }

        // Heat
        if (today is not null && !double.IsNaN(today.TMax))
        {
            if (today.TMax >= 35 || today.AppMax >= 40)
                list.Add(new Advisory("Heat stress", $"High of {today.TMax:0}° (feels like {Num.F(today.AppMax)}°). Water crops early, avoid midday field work.", AdvisoryLevel.Warning, "🌡️"));
            else if (today.TMax >= 32)
                list.Add(new Advisory("Heat", $"High of {today.TMax:0}°. Prefer early-morning field work.", AdvisoryLevel.Caution, "🌡️"));
        }

        // Wind / rain extremes
        var windy = r.Daily.Where(d => !double.IsNaN(d.GustMaxKmh)).MaxBy(d => d.GustMaxKmh);
        if (windy is not null && windy.GustMaxKmh >= 60) list.Add(new Advisory("Strong wind", $"Gusts up to {windy.GustMaxKmh:0} km/h on {windy.Date:dddd}; stake tall crops, secure nets and do not spray.", AdvisoryLevel.Warning, "💨"));
        else if (windy is not null && windy.GustMaxKmh >= 40) list.Add(new Advisory("Wind", $"Gusts up to {windy.GustMaxKmh:0} km/h on {windy.Date:dddd}; avoid spraying and protect young seedlings.", AdvisoryLevel.Caution, "💨"));

        var wettest = r.Daily.Where(d => !double.IsNaN(d.PrecipMm)).MaxBy(d => d.PrecipMm);
        if (wettest is not null && wettest.PrecipMm >= 50)
            list.Add(new Advisory("Heavy rain", $"{wettest.PrecipMm:0} mm expected on {wettest.Date:dddd}: risk of erosion on slopes and nutrient wash-out. Delay fertiliser.", AdvisoryLevel.Warning, "🌧️"));
        else if (wettest is not null && wettest.PrecipMm >= 20)
            list.Add(new Advisory("Rain", $"Wettest day: {wettest.Date:dddd} with {wettest.PrecipMm:0} mm. Plan fertiliser and harvest around it.", AdvisoryLevel.Info, "🌧️"));

        // UV
        double uv = Math.Max(now?.Uv ?? 0, today?.UvMax ?? 0);
        if (uv >= 8) list.Add(new Advisory("UV exposure", $"UV index up to {uv:0}. Workers need hats and sleeves between 10:00 and 15:00.", AdvisoryLevel.Caution, "😎"));

        // Field work trafficability
        if (now is not null && !double.IsNaN(now.SoilMoist0) && now.SoilMoist0 > 0.42)
            list.Add(new Advisory("Field work", "Topsoil is very wet; tillage or heavy machinery would compact the soil. Wait for it to drain.", AdvisoryLevel.Caution, "🚜"));

        // Growth
        double gdd = Gdd7(r);
        if (gdd > 0)
            list.Add(new Advisory("Thermal time", $"{gdd:0} growing degree-days (base 10 °C) accumulate over the next 7 days.", AdvisoryLevel.Info, "🌱"));

        return list;
    }
}
