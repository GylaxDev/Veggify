using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Veggify.Models;
using Veggify.Rules;
using Veggify.Services;
using Veggify.ViewModels;
using Veggify.Views.Controls;
using Windows.UI;

namespace Veggify.Views;

public sealed partial class HomePage : Page
{
    public HomePage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            App.Session.Updated += OnChanged;
            App.Session.StatusChanged += OnStatus;
            App.Session.CropSelected += OnChanged;
            App.Session.WeatherUpdated += OnChanged;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            App.Session.Updated -= OnChanged;
            App.Session.StatusChanged -= OnStatus;
            App.Session.CropSelected -= OnChanged;
            App.Session.WeatherUpdated -= OnChanged;
        };
    }

    private void OnChanged(object? sender, EventArgs e) => Refresh();
    private void OnStatus(object? sender, EventArgs e) { StatusLine.Text = App.Session.Status; UpdateBanner(App.Session); }

    private void HeroPlants_Click(object sender, RoutedEventArgs e) => (App.MainWindow as Veggify.MainWindow)?.NavigateTo("plants");

    private async void Retry_Click(object sender, RoutedEventArgs e)
    {
        RetryButton.IsEnabled = false;
        try { await App.Session.RetryAsync(); }
        finally { RetryButton.IsEnabled = true; }
    }

    /// <summary>Shows why data is missing (error, estimated chunks, no weather) with a Retry button.</summary>
    private void UpdateBanner(PlanningSession s)
    {
        string? icon = null, title = null, detail = null; Color fg = default, bg = default;
        if (s.IsLoading && !s.HasData) { Banner.Visibility = Visibility.Collapsed; return; }
        if (s.LoadError is not null)
        { icon = "wifi-off"; title = "Couldn't load site data"; detail = s.LoadError; fg = UiHelpers.Hex(183, 28, 28); bg = UiHelpers.Hex(253, 236, 236); }
        else if (s.EstimatedChunks > 0)
        { icon = "triangle-alert"; title = $"{s.EstimatedChunks} terrain chunks are estimated"; detail = "Their download failed (usually the elevation API rate limit). Values come from neighbouring chunks. Retry fetches only the missing ones."; fg = UiHelpers.Hex(160, 85, 0); bg = UiHelpers.Hex(255, 244, 225); }
        else if (s.HasData && s.Weather is null && !s.IsLoading)
        { icon = "cloud-off"; title = "Weather unavailable"; detail = s.WeatherError ?? "The forecast could not be loaded."; fg = UiHelpers.Hex(160, 85, 0); bg = UiHelpers.Hex(255, 244, 225); }

        if (icon is null) { Banner.Visibility = Visibility.Collapsed; return; }
        Banner.Visibility = Visibility.Visible;
        Banner.Background = new SolidColorBrush(bg);
        Banner.BorderBrush = new SolidColorBrush(Color.FromArgb(70, fg.R, fg.G, fg.B));
        BannerIconHost.Content = new LucideIcon(icon, 22, new SolidColorBrush(fg));
        BannerTitle.Text = title; BannerTitle.Foreground = new SolidColorBrush(fg);
        BannerDetail.Text = detail;
        RetryButton.IsEnabled = !s.IsLoading;
    }

    /// <summary>Placeholders so empty cards explain themselves instead of looking broken.</summary>
    private void ShowPlaceholders(PlanningSession s)
    {
        bool loading = s.IsLoading;
        string title = loading ? "Loading…" : "No data yet";
        string detail = loading ? "Fetching terrain, climate and weather." : "Press Retry to load this area.";
        TrendsHost.Child = UiHelpers.EmptyState("chart-spline", title, detail, loading);
        GradesHost.Child = UiHelpers.EmptyState("award", title, detail, loading);
        ForecastHost.Child = UiHelpers.EmptyState("trending-up", title, detail, loading);
        FinanceHost.Child = UiHelpers.EmptyState("wallet", title, detail, loading);
        SiteHost.Child = UiHelpers.EmptyState("mountain", title, detail, loading);
        CoverageHost.Child = null; CoverageTitle.Text = ""; CoverageCaption.Text = "";
        TrendsCaption.Text = ""; ForecastCaption.Text = "";
        ChipsHost.Children.Clear();
        KpiHost.Children.Clear(); KpiHost.ColumnDefinitions.Clear();
        var names = new (string T, string I)[] { ("Best crop", "sprout"), ("Mean elevation", "mountain"), ("Rainfall", "cloud-rain"), ("Mean temperature", "thermometer"), ("Profit / year", "banknote") };
        for (int i = 0; i < names.Length; i++)
        {
            KpiHost.ColumnDefinitions.Add(new ColumnDefinition());
            var t = UiHelpers.KpiTile(names[i].T, "–", loading ? "loading…" : "no data", Palette.Rgb(150, 160, 152), names[i].I);
            Grid.SetColumn(t, i); KpiHost.Children.Add(t);
        }
    }

    private void Refresh()
    {
        var s = App.Session;
        PlaceText.Text = s.LocationName;
        StatusLine.Text = s.Status;
        UpdateBanner(s);
        BuildWeather(s);
        if (s.Site is null || s.SiteClimate is null || s.Terrain is null || s.SelectedCrop is null) { ShowPlaceholders(s); return; }

        var clim = s.SiteClimate;
        var t = s.Terrain;
        var months = UiHelpers.MonthInitials();
        var best = s.Ranking[0];

        // header chips
        ChipsHost.Children.Clear();
        ChipsHost.Children.Add(UiHelpers.Chip(s.Center.ToString(), "map-pin"));
        ChipsHost.Children.Add(UiHelpers.Chip(ClimateProfile.ZoneOf(t.MeanElevation).ToString(), "mountain"));
        ChipsHost.Children.Add(UiHelpers.Chip(clim.TypeLabel, "thermometer"));
        if (t.Chunks is { } map)
            ChipsHost.Children.Add(UiHelpers.Chip($"{map.Placements.Count} chunks · {t.SideKm:0.#} km · {t.CellMeters:0} m cells",
                UiHelpers.Hex(224, 240, 226), UiHelpers.Hex(27, 94, 32), "layers"));

        // KPI strip
        KpiHost.Children.Clear();
        KpiHost.ColumnDefinitions.Clear();
        var kpis = new[]
        {
            UiHelpers.KpiTile("Best crop", best.Crop.Name, $"Grade {best.Grade} · {best.Score:P0}", Palette.GradeColor(best.Grade), "sprout"),
            UiHelpers.KpiTile("Mean elevation", $"{t.MeanElevation:0} m", $"relief {t.ReliefMeters:0} m · slope {t.MeanSlopeDeg:0.0}°", Palette.Rgb(139, 107, 74), "mountain"),
            UiHelpers.KpiTile("Rainfall", $"{clim.AnnualRainMm:N0} mm", $"{clim.DryMonths} dry months" + (double.IsNaN(clim.AridityIndex) ? "" : $" · P/ET₀ {clim.AridityIndex:0.00}"), Palette.Rgb(38, 139, 210), "cloud-rain"),
            UiHelpers.KpiTile("Mean temperature", $"{clim.MeanTempC:0.0}°C", $"at site elevation · {clim.TypeLabel}", Palette.Rgb(239, 108, 0), "thermometer"),
            UiHelpers.KpiTile("Profit / year", s.Finance is { } fin ? Fmt.Money(fin.ProfitPerYear) : "–", $"{s.SelectedCrop.Name} · 1 ha", Palette.Rgb(46, 125, 50), "banknote"),
        };
        for (int i = 0; i < kpis.Length; i++)
        {
            KpiHost.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(kpis[i], i);
            KpiHost.Children.Add(kpis[i]);
        }

        // Data trends: rainfall bars + ET0 line (primary), mean temperature line (secondary)
        var trends = new ChartPanel(170) { AxisLabels = months, YUnit = "mm", Y2Unit = "°C" };
        trends.TipLabels = Enumerable.Range(1, 12).Select(Fmt.MonthFull).ToList();
        trends.Series.Add(new ChartSeries { Name = "Rain", Kind = SeriesKind.Bars, Values = clim.Months.Select(m => m.RainfallMm).ToArray(), Color = Palette.Rgb(38, 139, 210), Unit = " mm", Format = "0" });
        if (clim.HasEt0)
            trends.Series.Add(new ChartSeries { Name = "ET₀", Kind = SeriesKind.Line, Values = clim.Months.Select(m => m.Et0Mm).ToArray(), Color = Palette.Rgb(121, 85, 72), Dashed = true, Unit = " mm", Format = "0" });
        trends.Series.Add(new ChartSeries { Name = "Mean temp", Kind = SeriesKind.Line, Secondary = true, Values = clim.Months.Select(m => m.MeanTempC).ToArray(), Color = Palette.Rgb(239, 108, 0), Unit = "°C", Format = "0.0" });
        TrendsHost.Child = trends;
        trends.Render();
        TrendsCaption.Text = $"Blue: rainfall · brown dashed: evapotranspiration · orange: mean temperature (right axis). {clim.AnnualRainMm:N0} mm/yr.";

        // Grades
        var gradeStack = new StackPanel { Spacing = 8 };
        foreach (var r in s.Ranking.Take(5))
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(UiHelpers.GradeBadge(r.Grade.ToString(), Palette.GradeColor(r.Grade)));
            var mid = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            mid.Children.Add(new TextBlock { Text = $"{r.Crop.Name} ({r.Crop.LocalName})", FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            mid.Children.Add(UiHelpers.HBar(r.Score, Palette.GradeColor(r.Grade), 5));
            Grid.SetColumn(mid, 1); row.Children.Add(mid);
            var sc = new TextBlock { Text = $"{r.Score:P0}", VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
            Grid.SetColumn(sc, 2); row.Children.Add(sc);
            gradeStack.Children.Add(row);
        }
        GradesHost.Child = gradeStack;

        // Area coverage of the selected crop (per-cell suitability across all chunks)
        var cov = s.GradeCoverage(s.SelectedCrop);
        CoverageTitle.Text = $"AREA COVERAGE · {s.SelectedCrop.Name.ToUpperInvariant()}";
        CoverageHost.Child = UiHelpers.StackedBar(cov.OrderBy(kv => kv.Key).Select(kv => (kv.Value, Palette.GradeColor(kv.Key))).ToList());
        CoverageCaption.Text = string.Join("  ", cov.OrderBy(kv => kv.Key).Where(kv => kv.Value >= 0.005).Select(kv => $"{kv.Key} {kv.Value:P0}"));

        // Forecast for selected crop
        var scores = s.Forecast.Select(f => f.Score).ToArray();
        var bestM = s.Forecast.MaxBy(f => f.Score)!;
        var fc = new ChartPanel(150) { AxisLabels = months, YMin = 0, YMax = 1, Highlight = bestM.Month - 1 };
        fc.TipLabels = Enumerable.Range(1, 12).Select(Fmt.MonthFull).ToList();
        fc.Series.Add(new ChartSeries { Name = "Suitability", Kind = SeriesKind.Bars, Values = scores, Format = "P0", ColorOf = i => Palette.ScoreColor(scores[i]) });
        ForecastHost.Child = fc;
        fc.Render();
        ForecastCaption.Text = $"{s.SelectedCrop.Name}: best planting month {Fmt.MonthFull(bestM.Month)} · predicted {bestM.YieldTonPerHa:0.0} t/ha";

        // Finance
        if (s.Finance is { } f)
        {
            double max = Math.Max(f.Revenue, f.Cost);
            FinanceHost.Child = new StackPanel
            {
                Spacing = 7,
                Children =
                {
                    UiHelpers.KeyValue("Crop (1 ha)", f.Crop.Name, true),
                    UiHelpers.BarRow("Revenue", f.Revenue / max, Palette.Rgb(46, 125, 50), Fmt.Money(f.Revenue), 70),
                    UiHelpers.BarRow("Cost", f.Cost / max, Palette.Rgb(198, 40, 40), Fmt.Money(f.Cost), 70),
                    UiHelpers.KeyValue("Profit / cycle", Fmt.Money(f.ProfitPerCycle), true),
                    UiHelpers.KeyValue($"Profit / year ({f.Crop.CyclesPerYear}x)", Fmt.Money(f.ProfitPerYear), true),
                    UiHelpers.KeyValue("ROI", $"{f.Roi:P0}"),
                    UiHelpers.KeyValue("Predicted yield", $"{f.YieldTonPerHa:0.0} t/ha"),
                },
            };
        }

        // Site
        var site = new StackPanel { Spacing = 6 };
        site.Children.Add(UiHelpers.KeyValue("Elevation (mean)", $"{t.MeanElevation:0} m", true));
        site.Children.Add(UiHelpers.KeyValue("Range", $"{t.MinElevation:0}–{t.MaxElevation:0} m"));
        site.Children.Add(UiHelpers.KeyValue("Mean slope", $"{t.MeanSlopeDeg:0.0}°"));
        site.Children.Add(UiHelpers.KeyValue("Zone", ClimateProfile.ZoneOf(t.MeanElevation).ToString()));
        site.Children.Add(UiHelpers.KeyValue("Climate", clim.TypeLabel));
        if (clim.HasDetail)
        {
            site.Children.Add(UiHelpers.KeyValue("Warmest month", $"{Fmt.MonthShort(clim.WarmestMonth.Month)} · {clim.WarmestMonth.MeanTempC:0.0}°C"));
            site.Children.Add(UiHelpers.KeyValue("Coolest month", $"{Fmt.MonthShort(clim.CoolestMonth.Month)} · {clim.CoolestMonth.MeanTempC:0.0}°C"));
        }
        site.Children.Add(UiHelpers.KeyValue("Wettest / driest", $"{Fmt.MonthShort(clim.WettestMonth.Month)} / {Fmt.MonthShort(clim.DriestMonth.Month)}"));
        if (t.Chunks is { } cm)
        {
            site.Children.Add(UiHelpers.KeyValue("Terrain chunks", $"{cm.Placements.Count} ({cm.CachedCount} cached)"));
            site.Children.Add(UiHelpers.KeyValue("Cell size", $"{t.CellMeters:0} m"));
        }
        SiteHost.Child = site;
    }

    private void BuildWeather(PlanningSession s)
    {
        if (s.Weather is not { } w)
        {
            WeatherIconHost.Content = new LucideIcon(s.IsLoading ? "cloud-sun" : "cloud-off", 40, UiHelpers.Brush(UiHelpers.Hex(140, 150, 144)), 1.75);
            TempText.Text = "–";
            DescText.Text = s.IsLoading ? "Loading weather…" : (s.WeatherError ?? "Weather unavailable");
            WeatherStatsHost.Child = null; WeatherSparkHost.Child = null;
            OutlookHost.Child = UiHelpers.EmptyState("cloud-off", s.IsLoading ? "Loading…" : "Forecast unavailable", "", s.IsLoading);
            AdvisoryHost.Child = UiHelpers.EmptyState("tractor", s.IsLoading ? "Loading…" : "No advisories", "Needs the weather forecast.", s.IsLoading);
            return;
        }
        var c = w.Current;
        var (tr, tg, tb) = WeatherCodes.IconTint(c.WeatherCode, c.IsDay);
        var tint = Palette.Rgb(tr, tg, tb);
        WeatherIconHost.Content = new Border
        {
            Width = 76, Height = 76, CornerRadius = new CornerRadius(22),
            Background = UiHelpers.Brush(Color.FromArgb(34, tint.R, tint.G, tint.B)),
            Child = new LucideIcon(w.IconName, 44, UiHelpers.Brush(tint), 1.75) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        TempText.Text = $"{c.TempC:0}°C";
        DescText.Text = $"{w.Description} · feels like {Num.F(c.ApparentC)}°";

        var now = w.NowHour; var today = w.Today;
        var grid = new Grid { ColumnSpacing = 14, RowSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var items = new (string K, string V)[]
        {
            ("Humidity", Num.F(c.HumidityPct, "0", " %")),
            ("Wind", $"{Num.F(c.WindKmh)} km/h {Compass.Name(c.WindDirDeg)}"),
            ("Rain today", Num.F(today?.PrecipMm ?? double.NaN, "0.#", " mm")),
            ("Rain chance", Num.F(today?.PrecipProbMax ?? double.NaN, "0", " %")),
            ("UV index", Num.F(Math.Max(now?.Uv ?? 0, 0), "0.#")),
            ("Pressure", Num.F(c.PressureMslHpa, "0", " hPa")),
        };
        for (int i = 0; i < items.Length; i++)
        {
            var row = UiHelpers.KeyValue(items[i].K, items[i].V);
            ((FrameworkElement)row).SetValue(Grid.RowProperty, i / 2);
            ((FrameworkElement)row).SetValue(Grid.ColumnProperty, i % 2);
            if (i % 2 == 0 && i / 2 >= grid.RowDefinitions.Count) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.Children.Add(row);
        }
        WeatherStatsHost.Child = grid;

        // next-24h temperature sparkline with rain-chance bars
        var next = w.NextHours(24);
        if (next.Count > 2)
        {
            var spark = new ChartPanel(90) { AxisLabels = next.Select(h => h.Time.ToString("HH")).ToList(), LabelEvery = 6 };
            spark.TipLabels = next.Select(h => h.Time.ToString("ddd HH:mm")).ToList();
            spark.Series.Add(new ChartSeries { Name = "Temp", Kind = SeriesKind.Area, Values = next.Select(h => h.TempC).ToArray(), Color = Palette.Rgb(239, 108, 0), Unit = "°C", Format = "0.0" });
            WeatherSparkHost.Child = spark;
            spark.Render();
        }

        // 7-day outlook
        var days = new Grid { ColumnSpacing = 8 };
        for (int i = 0; i < w.Daily.Count; i++)
        {
            days.ColumnDefinitions.Add(new ColumnDefinition());
            var d = w.Daily[i];
            var col = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
            col.Children.Add(new TextBlock { Text = i == 0 ? "Today" : d.Date.ToString("ddd"), FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
            var (dr, dg, db) = WeatherCodes.IconTint(d.Code, true);
            col.Children.Add(new LucideIcon(WeatherCodes.IconName(d.Code, true), 28, UiHelpers.Brush(Palette.Rgb(dr, dg, db)), 1.75) { HorizontalAlignment = HorizontalAlignment.Center });
            col.Children.Add(new TextBlock { Text = $"{Num.F(d.TMax)}° / {Num.F(d.TMin)}°", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
            var rain = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            rain.Children.Add(new LucideIcon("droplets", 12, UiHelpers.Brush(Palette.Rgb(38, 139, 210))) { VerticalAlignment = VerticalAlignment.Center });
            rain.Children.Add(new TextBlock { Text = $"{Num.F(d.PrecipMm, "0.#")} mm", FontSize = 11, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)) });
            col.Children.Add(rain);
            col.Children.Add(UiHelpers.HBar(double.IsNaN(d.PrecipProbMax) ? 0 : d.PrecipProbMax / 100, Palette.Rgb(38, 139, 210), 4));
            Grid.SetColumn(col, i);
            days.Children.Add(col);
        }
        OutlookHost.Child = days;

        // advisories (top 4 by severity)
        var adv = WeatherInsights.Build(w, s.SiteClimate).OrderByDescending(a => a.Level).Take(4).ToList();
        var stack = new StackPanel { Spacing = 8 };
        foreach (var a in adv) stack.Children.Add(UiHelpers.AdvisoryRow(a, compact: true));
        AdvisoryHost.Child = stack;
    }
}
