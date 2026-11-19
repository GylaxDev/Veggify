using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Veggify.Models;
using Veggify.Services;
using Veggify.ViewModels;
using Veggify.Views.Controls;
using Windows.UI;

namespace Veggify.Views;

public sealed partial class WeatherPage : Page
{
    private static readonly string[] Metrics =
    {
        "Temperature and dew point", "Rainfall and chance", "Wind and gusts", "Humidity and vapour pressure deficit",
        "UV index", "Soil temperature", "Soil moisture", "Evapotranspiration and solar radiation", "Cloud cover",
    };
    private bool _ready;

    public WeatherPage()
    {
        InitializeComponent();
        foreach (var m in Metrics) MetricBox.Items.Add(m);
        MetricBox.SelectedIndex = 0;
        _ready = true;
        Loaded += (_, _) => { App.Session.WeatherUpdated += OnChanged; Refresh(); };
        Unloaded += (_, _) => App.Session.WeatherUpdated -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e) => Refresh();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await App.Session.RefreshWeatherAsync();

    private void Metric_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && App.Session.Weather is { } w) BuildHourly(w);
    }

    private void Refresh()
    {
        var s = App.Session;
        Busy.IsActive = s.WeatherBusy;
        RefreshButton.IsEnabled = !s.WeatherBusy;
        if (s.Weather is not { } w)
        {
            Body.Visibility = Visibility.Collapsed;
            EmptyText.Visibility = Visibility.Visible;
            SubText.Text = s.LocationName;
            return;
        }
        Body.Visibility = Visibility.Visible;
        EmptyText.Visibility = Visibility.Collapsed;
        SubText.Text = $"{s.LocationName} · {w.Point} · model elevation {Num.F(w.ElevationM, "0", " m")} · {w.Timezone} · updated {w.Fetched:HH:mm}";

        BuildHero(w);
        BuildTiles(w);
        BuildHourly(w);
        BuildDaily(w);
        BuildSoil(w);
        BuildEnergy(w);
        var adv = WeatherInsights.Build(w, s.SiteClimate);
        var stack = new StackPanel { Spacing = 9 };
        foreach (var a in adv.OrderByDescending(a => a.Level)) stack.Children.Add(UiHelpers.AdvisoryRow(a));
        AdvisoryHost.Child = stack;
        BuildClimate(s);
    }

    private static string UvLabel(double uv) => double.IsNaN(uv) ? "" : uv switch
    {
        < 3 => "Low", < 6 => "Moderate", < 8 => "High", < 11 => "Very high", _ => "Extreme",
    };

    // ---------- hero ----------
    private void BuildHero(WeatherReport w)
    {
        var c = w.Current; var d = w.Today;
        var s = new StackPanel { Spacing = 6 };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        top.Children.Add(new Veggify.Views.Controls.LucideIcon(w.IconName, 64, new Microsoft.UI.Xaml.Media.SolidColorBrush(Palette.Rgb(WeatherCodes.IconTint(w.Current.WeatherCode, w.Current.IsDay).R, WeatherCodes.IconTint(w.Current.WeatherCode, w.Current.IsDay).G, WeatherCodes.IconTint(w.Current.WeatherCode, w.Current.IsDay).B)), 1.6) { VerticalAlignment = VerticalAlignment.Center });
        top.Children.Add(new TextBlock { Text = $"{c.TempC:0}°", FontSize = 62, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        s.Children.Add(top);
        s.Children.Add(new TextBlock { Text = w.Description, FontSize = 18 });
        s.Children.Add(UiHelpers.Caption($"Feels like {Num.F(c.ApparentC)}°  ·  {(c.IsDay ? "daytime" : "night")}  ·  observed {c.Time:HH:mm}"));
        if (d is not null)
        {
            s.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(UiHelpers.Hex(0, 0, 0, 22)), Margin = new Thickness(0, 6, 0, 6) });
            s.Children.Add(UiHelpers.KeyValue("Today high / low", $"{Num.F(d.TMax)}° / {Num.F(d.TMin)}°", true));
            s.Children.Add(UiHelpers.KeyValue("Feels like (max / min)", $"{Num.F(d.AppMax)}° / {Num.F(d.AppMin)}°"));
            s.Children.Add(UiHelpers.KeyValue("Sunrise", d.Sunrise?.ToString("HH:mm") ?? "–"));
            s.Children.Add(UiHelpers.KeyValue("Sunset", d.Sunset?.ToString("HH:mm") ?? "–"));
            s.Children.Add(UiHelpers.KeyValue("Daylight", Num.F(d.DaylightH, "0.0", " h")));
            s.Children.Add(UiHelpers.KeyValue("Sunshine", Num.F(d.SunshineH, "0.0", " h")));
        }
        HeroHost.Child = s;
    }

    // ---------- current tiles ----------
    private void BuildTiles(WeatherReport w)
    {
        var c = w.Current; var h = w.NowHour; var d = w.Today;
        TilesHost.Children.Clear();
        void Add(Border b) { b.Margin = new Thickness(0, 0, 8, 8); TilesHost.Children.Add(b); }

        Add(UiHelpers.MetricTile("droplets", "Humidity", Num.F(c.HumidityPct, "0", " %"), $"dew point {Num.F(h?.DewPointC ?? double.NaN, "0.0", "°")}"));

        var wind = UiHelpers.MetricTile("compass", "Wind", $"{Num.F(c.WindKmh, "0", " km/h")}", $"from {Compass.Name(c.WindDirDeg)} · gusts {Num.F(c.GustKmh)}");
        if (!double.IsNaN(c.WindDirDeg))
        {
            // arrow shows where the wind is blowing to: "➤" points east at 0°, so rotate by (to-bearing - 90)
            // Lucide "navigation" points up-right (45°); rotate so it points where the wind blows to.
            var arrow = new Veggify.Views.Controls.LucideIcon("navigation", 18)
            {
                RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
                RenderTransform = new RotateTransform { Angle = c.WindDirDeg + 180 - 45 },
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Opacity = 0.7,
            };
            var host = new Grid();
            var inner = wind.Child; wind.Child = null;
            host.Children.Add(inner is null ? new Grid() : inner);
            host.Children.Add(arrow);
            wind.Child = host;
        }
        Add(wind);

        Add(UiHelpers.MetricTile("gauge", "Pressure", Num.F(c.PressureMslHpa, "0", " hPa"), $"surface {Num.F(c.PressureSurfaceHpa, "0", " hPa")}"));
        Add(UiHelpers.MetricTile("cloud", "Cloud cover", Num.F(c.CloudPct, "0", " %"), ""));
        Add(UiHelpers.MetricTile("eye", "Visibility", Num.F(h?.VisibilityKm ?? double.NaN, "0.0", " km"), ""));
        double uv = Math.Max(h?.Uv ?? 0, 0);
        Add(UiHelpers.MetricTile("sun", "UV index", Num.F(uv, "0.0"), $"{UvLabel(uv)} · today max {Num.F(d?.UvMax ?? double.NaN, "0.0")}"));
        Add(UiHelpers.MetricTile("cloud-rain", "Rain now", Num.F(c.PrecipMm, "0.0", " mm"), $"showers {Num.F(c.ShowersMm, "0.0", " mm")}"));
        Add(UiHelpers.MetricTile("umbrella", "Rain today", Num.F(d?.PrecipMm ?? double.NaN, "0.0", " mm"), $"chance {Num.F(d?.PrecipProbMax ?? double.NaN, "0", " %")} · {Num.F(d?.PrecipHours ?? double.NaN)} h"));
        Add(UiHelpers.MetricTile("sprout", "Soil 0 cm", Num.F(h?.SoilTemp0 ?? double.NaN, "0.0", "°C"), $"6 cm {Num.F(h?.SoilTemp6 ?? double.NaN, "0.0", "°")}"));
        double rz = h is null ? double.NaN : WeatherInsights.RootZoneMoisture(h);
        Add(UiHelpers.MetricTile("flower-2", "Root-zone moisture", Num.F(rz, "0.00"), WeatherInsights.MoistureLabel(rz) + " · m³/m³"));
        Add(UiHelpers.MetricTile("waves", "Evapotranspiration", Num.F(d?.Et0Mm ?? double.NaN, "0.0", " mm"), "ET₀ today"));
        Add(UiHelpers.MetricTile("wind", "Vapour pressure deficit", Num.F(h?.VpdKpa ?? double.NaN, "0.00", " kPa"), "crop transpiration demand"));
    }

    // ---------- hourly chart ----------
    private void BuildHourly(WeatherReport w)
    {
        var hrs = w.NextHours(48);
        if (hrs.Count < 3) { HourlyHost.Child = null; HourlyCaption.Text = "Hourly data unavailable."; return; }
        var chart = new ChartPanel(200)
        {
            AxisLabels = hrs.Select(h => h.Time.Hour == 0 ? h.Time.ToString("ddd") : h.Time.ToString("HH")).ToList(),
            TipLabels = hrs.Select(h => h.Time.ToString("ddd HH:mm")).ToList(),
            LabelEvery = 3,
        };
        double[] V(Func<HourlyPoint, double> f) => hrs.Select(f).ToArray();
        Color orange = Palette.Rgb(239, 108, 0), blue = Palette.Rgb(38, 139, 210), green = Palette.Rgb(46, 125, 50),
              brown = Palette.Rgb(121, 85, 72), grey = Palette.Rgb(120, 144, 156), purple = Palette.Rgb(123, 31, 162);
        string caption = "";
        switch (MetricBox.SelectedIndex)
        {
            case 0:
                chart.YUnit = "°C";
                chart.Series.Add(new ChartSeries { Name = "Temperature", Kind = SeriesKind.Area, Values = V(h => h.TempC), Color = orange, Unit = "°C", Format = "0.0" });
                chart.Series.Add(new ChartSeries { Name = "Dew point", Kind = SeriesKind.Line, Values = V(h => h.DewPointC), Color = blue, Dashed = true, Unit = "°C", Format = "0.0" });
                caption = "When temperature and dew point converge, dew and fog become likely.";
                break;
            case 1:
                chart.YUnit = "mm"; chart.Y2Unit = "%"; chart.Y2Min = 0; chart.Y2Max = 100;
                chart.Series.Add(new ChartSeries { Name = "Rain", Kind = SeriesKind.Bars, Values = V(h => h.PrecipMm), Color = blue, Unit = " mm", Format = "0.0" });
                chart.Series.Add(new ChartSeries { Name = "Chance", Kind = SeriesKind.Line, Secondary = true, Values = V(h => h.PrecipProbPct), Color = purple, Unit = " %", Format = "0" });
                caption = $"Expected rain in 48 h: {hrs.Sum(h => double.IsNaN(h.PrecipMm) ? 0 : h.PrecipMm):0.0} mm.";
                break;
            case 2:
                chart.YUnit = "km/h";
                chart.Series.Add(new ChartSeries { Name = "Gusts", Kind = SeriesKind.Area, Values = V(h => h.GustKmh), Color = grey, Unit = " km/h", Format = "0" });
                chart.Series.Add(new ChartSeries { Name = "Wind", Kind = SeriesKind.Line, Values = V(h => h.WindKmh), Color = blue, Unit = " km/h", Format = "0" });
                caption = "Spraying is best below 12 km/h.";
                break;
            case 3:
                chart.YUnit = "%"; chart.Y2Unit = "kPa"; chart.YMin = 0; chart.YMax = 100;
                chart.Series.Add(new ChartSeries { Name = "Humidity", Kind = SeriesKind.Area, Values = V(h => h.HumidityPct), Color = blue, Unit = " %", Format = "0" });
                chart.Series.Add(new ChartSeries { Name = "VPD", Kind = SeriesKind.Line, Secondary = true, Values = V(h => h.VpdKpa), Color = orange, Unit = " kPa", Format = "0.00" });
                caption = "High humidity with warm air raises fungal risk; high VPD means plants lose water faster.";
                break;
            case 4:
                chart.YUnit = "UV"; chart.YMin = 0;
                chart.Series.Add(new ChartSeries { Name = "UV index", Kind = SeriesKind.Bars, Values = V(h => h.Uv), Color = purple, Format = "0.0" });
                caption = "UV 8 and above is very high: protect field workers around midday.";
                break;
            case 5:
                chart.YUnit = "°C";
                chart.Series.Add(new ChartSeries { Name = "0 cm", Kind = SeriesKind.Line, Values = V(h => h.SoilTemp0), Color = orange, Unit = "°C", Format = "0.0" });
                chart.Series.Add(new ChartSeries { Name = "6 cm", Kind = SeriesKind.Line, Values = V(h => h.SoilTemp6), Color = brown, Unit = "°C", Format = "0.0" });
                chart.Series.Add(new ChartSeries { Name = "18 cm", Kind = SeriesKind.Line, Values = V(h => h.SoilTemp18), Color = green, Unit = "°C", Format = "0.0" });
                caption = "Deeper layers change slowly; germination depends on the 0 to 6 cm layers.";
                break;
            case 6:
                chart.YUnit = "m³/m³";
                chart.Series.Add(new ChartSeries { Name = "0-1 cm", Kind = SeriesKind.Line, Values = V(h => h.SoilMoist0), Color = orange, Format = "0.000" });
                chart.Series.Add(new ChartSeries { Name = "3-9 cm", Kind = SeriesKind.Line, Values = V(h => h.SoilMoist3), Color = blue, Format = "0.000" });
                chart.Series.Add(new ChartSeries { Name = "9-27 cm", Kind = SeriesKind.Line, Values = V(h => h.SoilMoist9), Color = green, Format = "0.000" });
                caption = "Volumetric soil water content. Roots mostly draw from the 3 to 27 cm layers.";
                break;
            case 7:
                chart.YUnit = "mm"; chart.Y2Unit = "W/m²";
                chart.Series.Add(new ChartSeries { Name = "ET₀", Kind = SeriesKind.Bars, Values = V(h => h.Et0Mm), Color = brown, Unit = " mm", Format = "0.00" });
                chart.Series.Add(new ChartSeries { Name = "Radiation", Kind = SeriesKind.Area, Secondary = true, Values = V(h => h.RadiationWm2), Color = orange, Unit = " W/m²", Format = "0" });
                caption = $"Reference evapotranspiration over 48 h: {hrs.Sum(h => double.IsNaN(h.Et0Mm) ? 0 : h.Et0Mm):0.0} mm.";
                break;
            default:
                chart.YUnit = "%"; chart.YMin = 0; chart.YMax = 100;
                chart.Series.Add(new ChartSeries { Name = "Cloud cover", Kind = SeriesKind.Area, Values = V(h => h.CloudPct), Color = grey, Unit = " %", Format = "0" });
                break;
        }
        HourlyHost.Child = chart;
        HourlyCaption.Text = caption;
        chart.Render();
    }

    // ---------- daily ----------
    private void BuildDaily(WeatherReport w)
    {
        var g = new Grid { ColumnSpacing = 8 };
        double wMax = Math.Max(1, w.Daily.Select(d => double.IsNaN(d.PrecipMm) ? 0 : d.PrecipMm).DefaultIfEmpty(1).Max());
        for (int i = 0; i < w.Daily.Count; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var d = w.Daily[i];
            var col = new StackPanel { Spacing = 4 };
            col.Children.Add(new TextBlock { Text = i == 0 ? "Today" : d.Date.ToString("ddd"), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
            col.Children.Add(new TextBlock { Text = d.Date.ToString("d MMM"), FontSize = 11, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)), HorizontalAlignment = HorizontalAlignment.Center });
            col.Children.Add(new Veggify.Views.Controls.LucideIcon(WeatherCodes.IconName(d.Code, true), 32, new Microsoft.UI.Xaml.Media.SolidColorBrush(Palette.Rgb(WeatherCodes.IconTint(d.Code, true).R, WeatherCodes.IconTint(d.Code, true).G, WeatherCodes.IconTint(d.Code, true).B)), 1.75) { HorizontalAlignment = HorizontalAlignment.Center });
            col.Children.Add(new TextBlock { Text = WeatherCodes.Describe(d.Code), FontSize = 11, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            col.Children.Add(new TextBlock { Text = $"{Num.F(d.TMax)}° / {Num.F(d.TMin)}°", FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
            col.Children.Add(UiHelpers.HBar((d.PrecipMm) / wMax, Palette.Rgb(38, 139, 210), 6));
            col.Children.Add(new TextBlock { Text = $"{Num.F(d.PrecipMm, "0.#")} mm · {Num.F(d.PrecipProbMax, "0", "%")}", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
            col.Children.Add(new TextBlock { Text = $"💨 {Num.F(d.WindMaxKmh)} km/h {Compass.Name(d.WindDirDominant)}", FontSize = 11, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)), HorizontalAlignment = HorizontalAlignment.Center });
            col.Children.Add(new TextBlock { Text = $"UV {Num.F(d.UvMax, "0")} · ☀ {Num.F(d.SunshineH, "0.0")} h", FontSize = 11, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)), HorizontalAlignment = HorizontalAlignment.Center });
            col.Children.Add(new TextBlock { Text = $"ET₀ {Num.F(d.Et0Mm, "0.0")} mm", FontSize = 11, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)), HorizontalAlignment = HorizontalAlignment.Center });
            var card = new Border
            {
                Background = new SolidColorBrush(i == 0 ? UiHelpers.Hex(232, 245, 233) : UiHelpers.Hex(246, 247, 246)),
                CornerRadius = new CornerRadius(14), Padding = new Thickness(8, 10, 8, 10), Child = col,
            };
            Grid.SetColumn(card, i);
            g.Children.Add(card);
        }
        DailyHost.Child = g;
    }

    // ---------- soil ----------
    private void BuildSoil(WeatherReport w)
    {
        var h = w.NowHour;
        var s = new StackPanel { Spacing = 7 };
        if (h is null) { SoilHost.Child = UiHelpers.Caption("No soil data."); return; }
        s.Children.Add(UiHelpers.SectionTitle("TEMPERATURE BY DEPTH"));
        (string L, double V)[] temps = { ("0 cm", h.SoilTemp0), ("6 cm", h.SoilTemp6), ("18 cm", h.SoilTemp18), ("54 cm", h.SoilTemp54) };
        foreach (var (l, v) in temps)
            s.Children.Add(UiHelpers.BarRow(l, v / 40, Palette.Rgb(239, 108, 0), Num.F(v, "0.0", "°C"), 54));
        s.Children.Add(new Border { Height = 6 });
        s.Children.Add(UiHelpers.SectionTitle("MOISTURE BY DEPTH (m³/m³)"));
        (string L, double V)[] wet = { ("0-1 cm", h.SoilMoist0), ("1-3 cm", h.SoilMoist1), ("3-9 cm", h.SoilMoist3), ("9-27 cm", h.SoilMoist9), ("27-81 cm", h.SoilMoist27) };
        foreach (var (l, v) in wet)
            s.Children.Add(UiHelpers.BarRow(l, v / 0.5, Palette.Rgb(38, 139, 210), Num.F(v, "0.00"), 60));
        double rz = WeatherInsights.RootZoneMoisture(h);
        s.Children.Add(UiHelpers.KeyValue("Root zone", WeatherInsights.MoistureLabel(rz), true));
        SoilHost.Child = s;
    }

    // ---------- water and energy ----------
    private void BuildEnergy(WeatherReport w)
    {
        var h = w.NowHour; var d = w.Today;
        double wb = WeatherInsights.WaterBalance7(w);
        var s = new StackPanel { Spacing = 6 };
        s.Children.Add(UiHelpers.KeyValue("ET₀ today", Num.F(d?.Et0Mm ?? double.NaN, "0.0", " mm")));
        s.Children.Add(UiHelpers.KeyValue("Solar radiation now", Num.F(h?.RadiationWm2 ?? double.NaN, "0", " W/m²")));
        s.Children.Add(UiHelpers.KeyValue("Solar energy today", Num.F(d?.RadiationMJ ?? double.NaN, "0.0", " MJ/m²")));
        s.Children.Add(UiHelpers.KeyValue("Vapour pressure deficit", Num.F(h?.VpdKpa ?? double.NaN, "0.00", " kPa")));
        s.Children.Add(new Border { Height = 4 });
        s.Children.Add(UiHelpers.SectionTitle("NEXT 7 DAYS"));
        s.Children.Add(UiHelpers.KeyValue("Rainfall", $"{WeatherInsights.Rain7(w):0} mm"));
        s.Children.Add(UiHelpers.KeyValue("Evapotranspiration", $"{WeatherInsights.Et07(w):0} mm"));
        s.Children.Add(UiHelpers.KeyValue("Water balance", $"{wb:+0;-0} mm", true));
        s.Children.Add(UiHelpers.KeyValue("Growing degree-days (10 °C)", $"{WeatherInsights.Gdd7(w):0}"));
        s.Children.Add(new Border { Height = 4 });
        s.Children.Add(UiHelpers.SectionTitle("SPRAY WINDOWS (48 H)"));
        var wins = WeatherInsights.SprayWindows(w);
        if (wins.Count == 0) s.Children.Add(UiHelpers.Caption("None: too windy, wet or hot."));
        foreach (var win in wins.Take(4)) s.Children.Add(new TextBlock { Text = "• " + win.Describe(), FontSize = 13 });
        EnergyHost.Child = s;
    }

    // ---------- climate normals ----------
    private void BuildClimate(PlanningSession s)
    {
        ClimateHost.Children.Clear();
        ClimateHost.ColumnDefinitions.Clear();
        if (s.SiteClimate is not { } clim) { ClimateCard.Visibility = Visibility.Collapsed; return; }
        ClimateCard.Visibility = Visibility.Visible;
        var months = UiHelpers.MonthInitials();
        var full = Enumerable.Range(1, 12).Select(Fmt.MonthFull).ToList();

        var temp = new ChartPanel(190) { AxisLabels = months, TipLabels = full, YUnit = "°C" };
        if (clim.HasDetail)
            temp.Series.Add(new ChartSeries { Name = "Max / min", Kind = SeriesKind.Band, Values = clim.Months.Select(m => m.MaxTempC).ToArray(), Lower = clim.Months.Select(m => m.MinTempC).ToArray(), Color = Palette.Rgb(239, 108, 0), Unit = "°C", Format = "0.0" });
        temp.Series.Add(new ChartSeries { Name = "Mean", Kind = SeriesKind.Line, Values = clim.Months.Select(m => m.MeanTempC).ToArray(), Color = Palette.Rgb(198, 40, 40), Unit = "°C", Format = "0.0" });

        var rain = new ChartPanel(190) { AxisLabels = months, TipLabels = full, YUnit = "mm" };
        rain.Series.Add(new ChartSeries { Name = "Rain", Kind = SeriesKind.Bars, Values = clim.Months.Select(m => m.RainfallMm).ToArray(), Color = Palette.Rgb(38, 139, 210), Unit = " mm", Format = "0" });
        if (clim.HasEt0)
            rain.Series.Add(new ChartSeries { Name = "ET₀", Kind = SeriesKind.Line, Values = clim.Months.Select(m => m.Et0Mm).ToArray(), Color = Palette.Rgb(121, 85, 72), Dashed = true, Unit = " mm", Format = "0" });

        var left = new StackPanel { Spacing = 4 };
        left.Children.Add(UiHelpers.SectionTitle("TEMPERATURE BAND (MAX / MIN) AND MEAN"));
        left.Children.Add(temp);
        var right = new StackPanel { Spacing = 4 };
        right.Children.Add(UiHelpers.SectionTitle("RAINFALL VS EVAPOTRANSPIRATION"));
        right.Children.Add(rain);
        string extra = clim.HasEt0 ? $"Annual rain {clim.AnnualRainMm:N0} mm vs. ET₀ {clim.AnnualEt0Mm:N0} mm (ratio {clim.AridityIndex:0.00})" : $"Annual rain {clim.AnnualRainMm:N0} mm";
        if (!double.IsNaN(clim.AnnualRainyDays)) extra += $" · about {clim.AnnualRainyDays:0} rainy days a year";
        right.Children.Add(UiHelpers.Caption(extra + ". Months where the bar is below the dashed line need irrigation."));

        ClimateHost.ColumnDefinitions.Add(new ColumnDefinition());
        ClimateHost.ColumnDefinitions.Add(new ColumnDefinition());
        ClimateHost.Children.Add(left);
        Grid.SetColumn(right, 1);
        ClimateHost.Children.Add(right);
        temp.Render(); rain.Render();
    }
}
