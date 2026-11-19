using System.Globalization;

namespace Veggify.Models;

/// <summary>Instantaneous conditions (Open-Meteo "current" block). Missing values are NaN.</summary>
public sealed record CurrentConditions(
    DateTime Time, double TempC, double ApparentC, double HumidityPct, double PrecipMm, double RainMm, double ShowersMm,
    int CloudPct, double PressureMslHpa, double PressureSurfaceHpa, double WindKmh, double WindDirDeg, double GustKmh,
    bool IsDay, int WeatherCode);

/// <summary>One forecast hour, including agronomic variables (soil, evapotranspiration, vapour pressure deficit).</summary>
public sealed record HourlyPoint(
    DateTime Time, double TempC, double HumidityPct, double DewPointC, double PrecipProbPct, double PrecipMm,
    double CloudPct, double WindKmh, double GustKmh, double Uv, double VisibilityKm,
    double SoilTemp0, double SoilTemp6, double SoilTemp18, double SoilTemp54,
    double SoilMoist0, double SoilMoist1, double SoilMoist3, double SoilMoist9, double SoilMoist27,
    double Et0Mm, double VpdKpa, double RadiationWm2);

/// <summary>One forecast day.</summary>
public sealed record DailyPoint(
    DateTime Date, int Code, double TMax, double TMin, double AppMax, double AppMin,
    DateTime? Sunrise, DateTime? Sunset, double DaylightH, double SunshineH, double UvMax,
    double PrecipMm, double RainMm, double PrecipHours, double PrecipProbMax,
    double WindMaxKmh, double GustMaxKmh, double WindDirDominant, double RadiationMJ, double Et0Mm)
{
    public double TMean => (TMax + TMin) / 2;
    /// <summary>Growing degree days with a 10 °C base (simple average method, never negative).</summary>
    public double Gdd(double baseC = 10) => Math.Max(0, TMean - baseC);
}

/// <summary>Everything Open-Meteo returns for one location: now, next 7 days hourly and daily.</summary>
public sealed class WeatherReport
{
    public WeatherReport(GeoPoint point, double elevationM, string timezone, DateTime fetched,
                         CurrentConditions current, IReadOnlyList<HourlyPoint> hourly, IReadOnlyList<DailyPoint> daily)
    {
        Point = point; ElevationM = elevationM; Timezone = timezone; Fetched = fetched;
        Current = current; Hourly = hourly; Daily = daily;
    }

    public GeoPoint Point { get; }
    /// <summary>Elevation of the weather-model grid cell (m).</summary>
    public double ElevationM { get; }
    public string Timezone { get; }
    public DateTime Fetched { get; }
    public CurrentConditions Current { get; }
    public IReadOnlyList<HourlyPoint> Hourly { get; }
    public IReadOnlyList<DailyPoint> Daily { get; }

    public string Description => WeatherCodes.Describe(Current.WeatherCode);
    public string Icon => WeatherCodes.Icon(Current.WeatherCode, Current.IsDay);
    public string IconName => WeatherCodes.IconName(Current.WeatherCode, Current.IsDay);

    /// <summary>The hourly record for the current hour (agronomic values for "now").</summary>
    public HourlyPoint? NowHour => Hourly.LastOrDefault(h => h.Time <= Current.Time) ?? Hourly.FirstOrDefault();

    public IReadOnlyList<HourlyPoint> NextHours(int count)
    {
        var now = NowHour;
        if (now is null) return Array.Empty<HourlyPoint>();
        return Hourly.Where(h => h.Time >= now.Time).Take(count).ToList();
    }

    public DailyPoint? Today => Daily.FirstOrDefault(d => d.Date.Date == Current.Time.Date) ?? Daily.FirstOrDefault();
}

public static class WeatherCodes
{
    public static string Describe(int code) => code switch
    {
        0 => "Clear sky",
        1 => "Mainly clear",
        2 => "Partly cloudy",
        3 => "Overcast",
        45 => "Fog",
        48 => "Rime fog",
        51 => "Light drizzle",
        53 => "Drizzle",
        55 => "Dense drizzle",
        56 or 57 => "Freezing drizzle",
        61 => "Light rain",
        63 => "Rain",
        65 => "Heavy rain",
        66 or 67 => "Freezing rain",
        71 or 73 or 75 or 77 => "Snow",
        80 => "Light showers",
        81 => "Rain showers",
        82 => "Violent showers",
        85 or 86 => "Snow showers",
        95 => "Thunderstorm",
        96 or 99 => "Thunderstorm with hail",
        _ => "Cloudy",
    };

    /// <summary>Lucide icon name for a WMO weather code (see Views/Controls/LucideData.cs).</summary>
    public static string IconName(int code, bool isDay) => code switch
    {
        0 => isDay ? "sun" : "moon",
        1 => isDay ? "cloud-sun" : "cloud-moon",
        2 => isDay ? "cloud-sun" : "cloud-moon",
        3 => "cloud",
        45 or 48 => "cloud-fog",
        >= 51 and <= 57 => "cloud-drizzle",
        >= 61 and <= 67 => "cloud-rain",
        >= 71 and <= 77 => "cloud-snow",
        80 or 81 => isDay ? "cloud-sun-rain" : "cloud-moon-rain",
        82 => "cloud-rain",
        85 or 86 => "cloud-snow",
        96 or 99 => "cloud-hail",
        >= 95 => "cloud-lightning",
        _ => "cloud",
    };

    /// <summary>Accent colour (r,g,b) that matches the weather icon.</summary>
    public static (byte R, byte G, byte B) IconTint(int code, bool isDay) => code switch
    {
        0 => isDay ? ((byte)245, (byte)158, (byte)11) : ((byte)99, (byte)102, (byte)241),
        1 or 2 => ((byte)234, (byte)140, (byte)30),
        45 or 48 => ((byte)120, (byte)134, (byte)150),
        >= 51 and <= 67 or 80 or 81 or 82 => ((byte)38, (byte)139, (byte)210),
        >= 71 and <= 77 or 85 or 86 => ((byte)96, (byte)165, (byte)250),
        >= 95 => ((byte)124, (byte)58, (byte)237),
        _ => ((byte)100, (byte)116, (byte)139),
    };

    public static string Icon(int code, bool isDay) => code switch
    {
        0 => isDay ? "☀️" : "🌙",
        1 => isDay ? "🌤️" : "🌙",
        2 => "⛅",
        3 => "☁️",
        45 or 48 => "🌫️",
        >= 51 and <= 57 => "🌦️",
        >= 61 and <= 67 => "🌧️",
        >= 71 and <= 77 => "❄️",
        80 or 81 => "🌦️",
        82 => "🌧️",
        85 or 86 => "🌨️",
        >= 95 => "⛈️",
        _ => "☁️",
    };
}

public static class Compass
{
    private static readonly string[] Names =
        { "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW" };

    public static string Name(double deg) =>
        double.IsNaN(deg) ? "–" : Names[(int)Math.Round(((deg % 360) + 360) % 360 / 22.5) % 16];
}

/// <summary>Number formatting that renders missing (NaN) values as an en dash.</summary>
public static class Num
{
    public static string F(double v, string format = "0", string unit = "") =>
        double.IsNaN(v) || double.IsInfinity(v) ? "–" : v.ToString(format, CultureInfo.InvariantCulture) + unit;
}
