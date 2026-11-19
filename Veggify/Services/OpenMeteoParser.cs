using System.Globalization;
using System.Text.Json;
using Veggify.Models;

namespace Veggify.Services;

/// <summary>Pure JSON → model mapping for the Open-Meteo forecast and archive APIs (unit-testable, no I/O).</summary>
public static class OpenMeteoParser
{
    // ---------- request strings ----------
    public const string CurrentVars =
        "temperature_2m,relative_humidity_2m,apparent_temperature,is_day,precipitation,rain,showers,weather_code," +
        "cloud_cover,pressure_msl,surface_pressure,wind_speed_10m,wind_direction_10m,wind_gusts_10m";

    public const string HourlyVars =
        "temperature_2m,relative_humidity_2m,dew_point_2m,precipitation_probability,precipitation,cloud_cover," +
        "wind_speed_10m,wind_gusts_10m,uv_index,visibility," +
        "soil_temperature_0cm,soil_temperature_6cm,soil_temperature_18cm,soil_temperature_54cm," +
        "soil_moisture_0_to_1cm,soil_moisture_1_to_3cm,soil_moisture_3_to_9cm,soil_moisture_9_to_27cm,soil_moisture_27_to_81cm," +
        "et0_fao_evapotranspiration,vapour_pressure_deficit,shortwave_radiation";

    public const string DailyVars =
        "weather_code,temperature_2m_max,temperature_2m_min,apparent_temperature_max,apparent_temperature_min," +
        "sunrise,sunset,daylight_duration,sunshine_duration,uv_index_max,precipitation_sum,rain_sum,precipitation_hours," +
        "precipitation_probability_max,wind_speed_10m_max,wind_gusts_10m_max,wind_direction_10m_dominant," +
        "shortwave_radiation_sum,et0_fao_evapotranspiration";

    public const string ArchiveDailyDetailed =
        "temperature_2m_mean,temperature_2m_max,temperature_2m_min,precipitation_sum,et0_fao_evapotranspiration," +
        "shortwave_radiation_sum,wind_speed_10m_max";
    public const string ArchiveDailyBasic = "temperature_2m_mean,precipitation_sum";

    // ---------- helpers ----------
    private static double D(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : double.NaN;

    private static double[] Doubles(JsonElement parent, string name, int n)
    {
        var a = new double[n];
        Array.Fill(a, double.NaN);
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return a;
        int len = Math.Min(n, arr.GetArrayLength());
        for (int i = 0; i < len; i++) a[i] = D(arr[i]);
        return a;
    }

    private static string?[] Strings(JsonElement parent, string name, int n)
    {
        var a = new string?[n];
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return a;
        int len = Math.Min(n, arr.GetArrayLength());
        for (int i = 0; i < len; i++) a[i] = arr[i].ValueKind == JsonValueKind.String ? arr[i].GetString() : null;
        return a;
    }

    private static double Cur(JsonElement cur, string name) =>
        cur.TryGetProperty(name, out var v) ? D(v) : double.NaN;

    private static DateTime ParseTime(string s) =>
        DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.None);

    private static DateTime? TryTime(string? s) => s is null ? null : ParseTime(s);

    private static double Or(double v, double fallback) => double.IsNaN(v) ? fallback : v;

    // ---------- forecast ----------
    public static WeatherReport ParseForecast(JsonElement root, GeoPoint point, DateTime? fetched = null)
    {
        var cur = root.GetProperty("current");
        var current = new CurrentConditions(
            ParseTime(cur.GetProperty("time").GetString()!),
            Cur(cur, "temperature_2m"), Cur(cur, "apparent_temperature"), Cur(cur, "relative_humidity_2m"),
            Cur(cur, "precipitation"), Cur(cur, "rain"), Cur(cur, "showers"),
            (int)Or(Cur(cur, "cloud_cover"), 0), Cur(cur, "pressure_msl"), Cur(cur, "surface_pressure"),
            Cur(cur, "wind_speed_10m"), Cur(cur, "wind_direction_10m"), Cur(cur, "wind_gusts_10m"),
            Cur(cur, "is_day") >= 0.5, (int)Or(Cur(cur, "weather_code"), 0));

        var hourly = new List<HourlyPoint>();
        if (root.TryGetProperty("hourly", out var hr) && hr.TryGetProperty("time", out var ht))
        {
            int n = ht.GetArrayLength();
            var t = Strings(hr, "time", n);
            double[] G(string k) => Doubles(hr, k, n);
            var temp = G("temperature_2m"); var rh = G("relative_humidity_2m"); var dew = G("dew_point_2m");
            var pop = G("precipitation_probability"); var pr = G("precipitation"); var cc = G("cloud_cover");
            var ws = G("wind_speed_10m"); var wg = G("wind_gusts_10m"); var uv = G("uv_index"); var vis = G("visibility");
            var s0 = G("soil_temperature_0cm"); var s6 = G("soil_temperature_6cm");
            var s18 = G("soil_temperature_18cm"); var s54 = G("soil_temperature_54cm");
            var m0 = G("soil_moisture_0_to_1cm"); var m1 = G("soil_moisture_1_to_3cm"); var m3 = G("soil_moisture_3_to_9cm");
            var m9 = G("soil_moisture_9_to_27cm"); var m27 = G("soil_moisture_27_to_81cm");
            var et = G("et0_fao_evapotranspiration"); var vpd = G("vapour_pressure_deficit"); var rad = G("shortwave_radiation");
            for (int i = 0; i < n; i++)
            {
                if (t[i] is null) continue;
                hourly.Add(new HourlyPoint(ParseTime(t[i]!), temp[i], rh[i], dew[i], pop[i], pr[i], cc[i], ws[i], wg[i], uv[i],
                    vis[i] / 1000.0, s0[i], s6[i], s18[i], s54[i], m0[i], m1[i], m3[i], m9[i], m27[i], et[i], vpd[i], rad[i]));
            }
        }

        var daily = new List<DailyPoint>();
        if (root.TryGetProperty("daily", out var dr) && dr.TryGetProperty("time", out var dt))
        {
            int n = dt.GetArrayLength();
            var t = Strings(dr, "time", n);
            double[] G(string k) => Doubles(dr, k, n);
            var code = G("weather_code"); var tmax = G("temperature_2m_max"); var tmin = G("temperature_2m_min");
            var amax = G("apparent_temperature_max"); var amin = G("apparent_temperature_min");
            var sr = Strings(dr, "sunrise", n); var ss = Strings(dr, "sunset", n);
            var dl = G("daylight_duration"); var sun = G("sunshine_duration"); var uv = G("uv_index_max");
            var pr = G("precipitation_sum"); var rain = G("rain_sum"); var ph = G("precipitation_hours");
            var pp = G("precipitation_probability_max"); var wm = G("wind_speed_10m_max"); var wgm = G("wind_gusts_10m_max");
            var wd = G("wind_direction_10m_dominant"); var rad = G("shortwave_radiation_sum"); var et = G("et0_fao_evapotranspiration");
            for (int i = 0; i < n; i++)
            {
                if (t[i] is null) continue;
                daily.Add(new DailyPoint(ParseTime(t[i]!), (int)Or(code[i], 0), tmax[i], tmin[i], amax[i], amin[i],
                    TryTime(sr[i]), TryTime(ss[i]), dl[i] / 3600.0, sun[i] / 3600.0, uv[i], pr[i], rain[i], ph[i], pp[i],
                    wm[i], wgm[i], wd[i], rad[i], et[i]));
            }
        }

        double elevation = root.TryGetProperty("elevation", out var el) ? D(el) : double.NaN;
        string tz = root.TryGetProperty("timezone", out var tzp) && tzp.ValueKind == JsonValueKind.String ? tzp.GetString()! : "";
        return new WeatherReport(point, elevation, tz, fetched ?? DateTime.Now, current, hourly, daily);
    }

    // ---------- archive → monthly normals ----------
    public static ClimateProfile ParseArchive(JsonElement root, int years)
    {
        var daily = root.GetProperty("daily");
        int n = daily.GetProperty("time").GetArrayLength();
        var times = Strings(daily, "time", n);
        var tMean = Doubles(daily, "temperature_2m_mean", n);
        var tMax = Doubles(daily, "temperature_2m_max", n);
        var tMin = Doubles(daily, "temperature_2m_min", n);
        var rain = Doubles(daily, "precipitation_sum", n);
        var et0 = Doubles(daily, "et0_fao_evapotranspiration", n);
        var sol = Doubles(daily, "shortwave_radiation_sum", n);
        var wind = Doubles(daily, "wind_speed_10m_max", n);

        var s = new Acc[12];
        for (int i = 0; i < n; i++)
        {
            if (times[i] is null) continue;
            int m = int.Parse(times[i]!.AsSpan(5, 2), CultureInfo.InvariantCulture) - 1;
            s[m].Add(ref s[m].T, ref s[m].Tn, tMean[i]);
            s[m].Add(ref s[m].Tx, ref s[m].TxN, tMax[i]);
            s[m].Add(ref s[m].Tl, ref s[m].TlN, tMin[i]);
            s[m].Add(ref s[m].So, ref s[m].SoN, sol[i]);
            s[m].Add(ref s[m].W, ref s[m].WN, wind[i]);
            if (!double.IsNaN(rain[i])) { s[m].R += rain[i]; if (rain[i] >= 1.0) s[m].RainDays++; s[m].RN++; }
            if (!double.IsNaN(et0[i])) { s[m].E += et0[i]; s[m].EN++; }
        }

        double Avg(double sum, int cnt) => cnt > 0 ? sum / cnt : double.NaN;
        var months = Enumerable.Range(0, 12).Select(m => new MonthlyClimate(
            m + 1,
            s[m].Tn > 0 ? s[m].T / s[m].Tn : 0,
            s[m].R / Math.Max(years, 1),
            Avg(s[m].Tx, s[m].TxN), Avg(s[m].Tl, s[m].TlN),
            s[m].EN > 0 ? s[m].E / Math.Max(years, 1) : double.NaN,
            s[m].RN > 0 ? s[m].RainDays / (double)Math.Max(years, 1) : double.NaN,
            Avg(s[m].So, s[m].SoN),   // mean daily MJ/m²
            Avg(s[m].W, s[m].WN))).ToList();

        double refElev = root.TryGetProperty("elevation", out var el) && el.ValueKind == JsonValueKind.Number ? el.GetDouble() : 0;
        return new ClimateProfile(months, refElev);
    }

    private struct Acc
    {
        public double T, Tx, Tl, So, W, R, E;
        public int Tn, TxN, TlN, SoN, WN, RN, EN, RainDays;
        public void Add(ref double sum, ref int cnt, double v) { if (!double.IsNaN(v)) { sum += v; cnt++; } }
    }
}
