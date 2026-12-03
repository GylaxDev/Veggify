using Microsoft.UI;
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
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.Session.Updated += OnChanged;
        App.Session.StatusChanged += OnStatus;
        App.Session.CropSelected += OnChanged;
        App.Session.WeatherUpdated += OnChanged;
        App.Session.HistoryUpdated += OnHistoryChanged;
        Refresh();
        await RefreshDatabaseSummaryAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.Session.Updated -= OnChanged;
        App.Session.StatusChanged -= OnStatus;
        App.Session.CropSelected -= OnChanged;
        App.Session.WeatherUpdated -= OnChanged;
        App.Session.HistoryUpdated -= OnHistoryChanged;
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        Refresh();
        _ = RefreshDatabaseSummaryAsync();
    }

    private void OnHistoryChanged(object? sender, EventArgs e) => _ = RefreshDatabaseSummaryAsync();

    private void OnStatus(object? sender, EventArgs e) { StatusLine.Text = App.Session.Status; UpdateBanner(App.Session); }

    private void HeroPlants_Click(object sender, RoutedEventArgs e) => (App.MainWindow as Veggify.MainWindow)?.NavigateTo("plants");
    private void ViewHistory_Click(object sender, RoutedEventArgs e) => (App.MainWindow as Veggify.MainWindow)?.NavigateTo("history");
    private void ViewInventory_Click(object sender, RoutedEventArgs e) => (App.MainWindow as Veggify.MainWindow)?.NavigateTo("inventory");

    private async void Retry_Click(object sender, RoutedEventArgs e)
    {
        RetryButton.IsEnabled = false;
        try { await App.Session.RetryAsync(); }
        finally { RetryButton.IsEnabled = true; }
    }

    private async Task RefreshDatabaseSummaryAsync()
    {
        try
        {
            var db = App.Session.InventoryStore;
            var stats = await db.GetDashboardStatsAsync();
            var recent = await db.GetAnalysesAsync(limit: 5);
            var items = await db.GetItemsAsync();

            // 1. Ringkasan Database
            DbStatsHost.Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    UiHelpers.KeyValue("Total analisis tersimpan", stats.TotalAnalyses.ToString(), true),
                    UiHelpers.KeyValue("Analisis berstatus selesai", stats.CompletedAnalyses.ToString()),
                    UiHelpers.KeyValue("Total jenis barang inventaris", stats.TotalInventoryItems.ToString(), true),
                    UiHelpers.KeyValue("Total valuasi inventaris", Fmt.Money(stats.TotalInventoryValue)),
                    UiHelpers.KeyValue("Barang dengan stok rendah", stats.LowStockCount.ToString(), stats.LowStockCount > 0),
                },
            };

            // 2. Aktivitas Analisis Terbaru
            if (recent.Count == 0)
            {
                RecentAnalysesHost.Child = UiHelpers.EmptyState("history", "Belum ada riwayat analisis", "Gunakan tombol Analisis Baru untuk menjalankan dan menyimpan analisis pertama Anda.");
            }
            else
            {
                var stack = new StackPanel { Spacing = 6 };
                foreach (var rec in recent)
                {
                    var btn = new Button
                    {
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Background = UiHelpers.Brush(Theme.Subtle),
                        BorderBrush = UiHelpers.Brush(Theme.Border),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(12),
                        Padding = new Thickness(12, 8, 12, 8),
                    };
                    var row = new Grid { ColumnSpacing = 8 };
                    row.ColumnDefinitions.Add(new ColumnDefinition());
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var left = new StackPanel { Spacing = 2 };
                    left.Children.Add(new TextBlock { Text = rec.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                    left.Children.Add(new TextBlock { Text = $"{rec.LocationName} · {rec.CropSummary}", FontSize = 11, Foreground = UiHelpers.Brush(Theme.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
                    var right = new TextBlock { Text = rec.DateText, FontSize = 11, Foreground = UiHelpers.Brush(Theme.Muted), VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetColumn(right, 1);
                    row.Children.Add(left);
                    row.Children.Add(right);
                    btn.Content = row;
                    long openId = rec.Id;
                    btn.Click += (_, _) =>
                    {
                        AnalysisHistoryPage.PendingOpenId = openId;
                        (App.MainWindow as MainWindow)?.NavigateTo("history");
                    };
                    stack.Children.Add(btn);
                }
                RecentAnalysesHost.Child = stack;
            }

            // 3. Ringkasan Inventaris
            if (items.Count == 0)
            {
                InventorySummaryHost.Child = UiHelpers.EmptyState("package", "Inventaris masih kosong", "Tambahkan stok benih, pupuk, atau peralatan di halaman Inventaris.");
            }
            else
            {
                var low = items.Where(i => i.IsLowStock).Take(5).ToList();
                var shown = low.Count > 0 ? low : items.Take(5).ToList();
                var stack = new StackPanel { Spacing = 6 };
                stack.Children.Add(new TextBlock
                {
                    Text = low.Count > 0 ? $"{stats.LowStockCount} barang perlu restok:" : "Daftar stok inventaris teratas:",
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiHelpers.Brush(low.Count > 0 ? UiHelpers.Hex(183, 28, 28) : Theme.Muted),
                });
                foreach (var it in shown)
                {
                    stack.Children.Add(UiHelpers.KeyValue(it.ItemName, $"{it.Quantity:N2} {it.Unit}" + (it.IsLowStock ? " (Rendah)" : ""), it.IsLowStock));
                }
                InventorySummaryHost.Child = stack;
            }
        }
        catch (Exception ex)
        {
            DbStatsHost.Child = UiHelpers.EmptyState("triangle-alert", "Database tidak dapat dibaca", ex.Message);
        }
    }

    private void UpdateBanner(PlanningSession s)
    {
        string? icon = null, title = null, detail = null; Color fg = default, bg = default;
        if (s.IsLoading && !s.HasData) { Banner.Visibility = Visibility.Collapsed; return; }
        if (s.LoadError is not null)
        { icon = "wifi-off"; title = "Gagal memuat data lokasi"; detail = s.LoadError; fg = UiHelpers.Hex(183, 28, 28); bg = UiHelpers.Hex(253, 236, 236); }
        else if (s.EstimatedChunks > 0)
        { icon = "triangle-alert"; title = $"{s.EstimatedChunks} chunk medan masih estimasi"; detail = "Sebagian unduhan gagal (biasanya karena batas permintaan API elevasi). Nilai diperkirakan dari chunk sekitar. Tekan Coba Lagi untuk mengambil sisanya."; fg = UiHelpers.Hex(160, 85, 0); bg = UiHelpers.Hex(255, 244, 225); }
        else if (s.HasData && s.Weather is null && !s.IsLoading)
        { icon = "cloud-off"; title = "Cuaca tidak tersedia"; detail = s.WeatherError ?? "Prakiraan cuaca gagal dimuat."; fg = UiHelpers.Hex(160, 85, 0); bg = UiHelpers.Hex(255, 244, 225); }

        if (icon is null) { Banner.Visibility = Visibility.Collapsed; return; }
        Banner.Visibility = Visibility.Visible;
        if (Theme.IsDark) { bg = Color.FromArgb(48, fg.R, fg.G, fg.B); fg = Palette.Lerp(fg, Colors.White, 0.65); }
        Banner.Background = new SolidColorBrush(bg);
        Banner.BorderBrush = new SolidColorBrush(Color.FromArgb(70, fg.R, fg.G, fg.B));
        BannerIconHost.Content = new LucideIcon(icon, 22, new SolidColorBrush(fg));
        BannerTitle.Text = title; BannerTitle.Foreground = new SolidColorBrush(fg);
        BannerDetail.Text = detail;
        RetryButton.IsEnabled = !s.IsLoading;
    }

    private void ShowPlaceholders(PlanningSession s)
    {
        bool loading = s.IsLoading;
        string title = loading ? "Memuat…" : "Belum ada data";
        string detail = loading ? "Mengambil data medan, iklim, dan cuaca." : "Tekan Coba Lagi untuk memuat lokasi ini.";
        TrendsHost.Child = UiHelpers.EmptyState("chart-spline", title, detail, loading);
        GradesHost.Child = UiHelpers.EmptyState("award", title, detail, loading);
        ForecastHost.Child = UiHelpers.EmptyState("trending-up", title, detail, loading);
        FinanceHost.Child = UiHelpers.EmptyState("wallet", title, detail, loading);
        SiteHost.Child = UiHelpers.EmptyState("mountain", title, detail, loading);
        CoverageHost.Child = null; CoverageTitle.Text = ""; CoverageCaption.Text = "";
        TrendsCaption.Text = ""; ForecastCaption.Text = "";
        ChipsHost.Children.Clear();
        KpiHost.Children.Clear(); KpiHost.ColumnDefinitions.Clear();
        var names = new (string T, string I)[] { ("Tanaman terbaik", "sprout"), ("Elevasi rata-rata", "mountain"), ("Curah hujan", "cloud-rain"), ("Suhu rata-rata", "thermometer"), ("Laba / tahun (est.)", "banknote") };
        for (int i = 0; i < names.Length; i++)
        {
            KpiHost.ColumnDefinitions.Add(new ColumnDefinition());
            var t = UiHelpers.KpiTile(names[i].T, "–", loading ? "memuat…" : "belum ada data", Palette.Rgb(150, 160, 152), names[i].I);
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

        ChipsHost.Children.Clear();
        var glassBg = UiHelpers.Hex(255, 255, 255, 40); var glassFg = UiHelpers.Hex(255, 255, 255);
        ChipsHost.Children.Add(UiHelpers.Chip(s.Center.ToString(), glassBg, glassFg, "map-pin"));
        ChipsHost.Children.Add(UiHelpers.Chip(ClimateProfile.ZoneOf(t.MeanElevation).ToString(), glassBg, glassFg, "mountain"));
        ChipsHost.Children.Add(UiHelpers.Chip(clim.TypeLabel, glassBg, glassFg, "thermometer"));
        if (t.Chunks is { } map)
            ChipsHost.Children.Add(UiHelpers.Chip($"{map.Placements.Count} chunk · {t.SideKm:0.#} km · sel {t.CellMeters:0} m",
                UiHelpers.Hex(198, 231, 139, 64), UiHelpers.Hex(226, 245, 190), "layers"));

        KpiHost.Children.Clear();
        KpiHost.ColumnDefinitions.Clear();
        var kpis = new[]
        {
            UiHelpers.KpiTile("Tanaman terbaik", best.Crop.Name, $"Grade {best.Grade} · {best.Score:P0}", Palette.GradeColor(best.Grade), "sprout"),
            UiHelpers.KpiTile("Elevasi rata-rata", $"{t.MeanElevation:0} m", $"relief {t.ReliefMeters:0} m · lereng {t.MeanSlopeDeg:0.0}°", Palette.Rgb(139, 107, 74), "mountain"),
            UiHelpers.KpiTile("Curah hujan", $"{clim.AnnualRainMm:N0} mm", $"{clim.DryMonths} bulan kering" + (double.IsNaN(clim.AridityIndex) ? "" : $" · P/ET₀ {clim.AridityIndex:0.00}"), Palette.Rgb(38, 139, 210), "cloud-rain"),
            UiHelpers.KpiTile("Suhu rata-rata", $"{clim.MeanTempC:0.0}°C", $"elevasi lokasi · {clim.TypeLabel}", Palette.Rgb(239, 108, 0), "thermometer"),
            UiHelpers.KpiTile("Laba / tahun (est.)", s.Finance is { } fin ? Fmt.Money(fin.ProfitPerYear) : "–", $"{s.SelectedCrop.Name} · 1 ha", Palette.Rgb(46, 125, 50), "banknote"),
        };
        for (int i = 0; i < kpis.Length; i++)
        {
            KpiHost.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(kpis[i], i);
            KpiHost.Children.Add(kpis[i]);
        }

        var trends = new ChartPanel(170) { AxisLabels = months, YUnit = "mm", Y2Unit = "°C" };
        trends.TipLabels = Enumerable.Range(1, 12).Select(Fmt.MonthFull).ToList();
        trends.Series.Add(new ChartSeries { Name = "Hujan", Kind = SeriesKind.Bars, Values = clim.Months.Select(m => m.RainfallMm).ToArray(), Color = Palette.Rgb(38, 139, 210), Unit = " mm", Format = "0" });
        if (clim.HasEt0)
            trends.Series.Add(new ChartSeries { Name = "ET₀", Kind = SeriesKind.Line, Values = clim.Months.Select(m => m.Et0Mm).ToArray(), Color = Palette.Rgb(121, 85, 72), Dashed = true, Unit = " mm", Format = "0" });
        trends.Series.Add(new ChartSeries { Name = "Suhu rata", Kind = SeriesKind.Line, Secondary = true, Values = clim.Months.Select(m => m.MeanTempC).ToArray(), Color = Palette.Rgb(239, 108, 0), Unit = "°C", Format = "0.0" });
        TrendsHost.Child = trends;
        trends.Render();
        TrendsCaption.Text = $"Biru: curah hujan · cokelat putus: evapotranspirasi · oranye: suhu rata-rata (sumbu kanan). {clim.AnnualRainMm:N0} mm/thn.";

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

        var cov = s.GradeCoverage(s.SelectedCrop);
        CoverageTitle.Text = $"CAKUPAN AREA · {s.SelectedCrop.Name.ToUpperInvariant()}";
        CoverageHost.Child = UiHelpers.StackedBar(cov.OrderBy(kv => kv.Key).Select(kv => (kv.Value, Palette.GradeColor(kv.Key))).ToList());
        CoverageCaption.Text = string.Join("  ", cov.OrderBy(kv => kv.Key).Where(kv => kv.Value >= 0.005).Select(kv => $"{kv.Key} {kv.Value:P0}"));

        var scores = s.Forecast.Select(f => f.Score).ToArray();
        var bestM = s.Forecast.MaxBy(f => f.Score)!;
        var fc = new ChartPanel(150) { AxisLabels = months, YMin = 0, YMax = 1, Highlight = bestM.Month - 1 };
        fc.TipLabels = Enumerable.Range(1, 12).Select(Fmt.MonthFull).ToList();
        fc.Series.Add(new ChartSeries { Name = "Kesesuaian", Kind = SeriesKind.Bars, Values = scores, Format = "P0", ColorOf = i => Palette.ScoreColor(scores[i]) });
        ForecastHost.Child = fc;
        fc.Render();
        ForecastCaption.Text = $"{s.SelectedCrop.Name}: bulan tanam terbaik {Fmt.MonthFull(bestM.Month)} · perkiraan {bestM.YieldTonPerHa:0.0} t/ha";

        if (s.Finance is { } f)
        {
            double max = Math.Max(f.Revenue, f.Cost);
            FinanceHost.Child = new StackPanel
            {
                Spacing = 7,
                Children =
                {
                    UiHelpers.KeyValue("Tanaman (1 ha)", f.Crop.Name, true),
                    UiHelpers.BarRow("Pendapatan", f.Revenue / max, Palette.Rgb(46, 125, 50), Fmt.Money(f.Revenue), 76),
                    UiHelpers.BarRow("Biaya", f.Cost / max, Palette.Rgb(198, 40, 40), Fmt.Money(f.Cost), 76),
                    UiHelpers.KeyValue("Laba / siklus (est.)", Fmt.Money(f.ProfitPerCycle), true),
                    UiHelpers.KeyValue($"Laba / tahun ({f.Crop.CyclesPerYear}x)", Fmt.Money(f.ProfitPerYear), true),
                    UiHelpers.KeyValue("ROI (estimasi)", $"{f.Roi:P0}"),
                    UiHelpers.KeyValue("Perkiraan hasil", $"{f.YieldTonPerHa:0.0} t/ha"),
                },
            };
        }

        var site = new StackPanel { Spacing = 6 };
        site.Children.Add(UiHelpers.KeyValue("Elevasi rata-rata", $"{t.MeanElevation:0} m", true));
        site.Children.Add(UiHelpers.KeyValue("Rentang elevasi", $"{t.MinElevation:0}–{t.MaxElevation:0} m"));
        site.Children.Add(UiHelpers.KeyValue("Kemiringan rata-rata", $"{t.MeanSlopeDeg:0.0}°"));
        site.Children.Add(UiHelpers.KeyValue("Zona ketinggian", ClimateProfile.ZoneOf(t.MeanElevation).ToString()));
        site.Children.Add(UiHelpers.KeyValue("Iklim", clim.TypeLabel));
        if (clim.HasDetail)
        {
            site.Children.Add(UiHelpers.KeyValue("Bulan terpanas", $"{Fmt.MonthShort(clim.WarmestMonth.Month)} · {clim.WarmestMonth.MeanTempC:0.0}°C"));
            site.Children.Add(UiHelpers.KeyValue("Bulan terdingin", $"{Fmt.MonthShort(clim.CoolestMonth.Month)} · {clim.CoolestMonth.MeanTempC:0.0}°C"));
        }
        site.Children.Add(UiHelpers.KeyValue("Terbasah / terkering", $"{Fmt.MonthShort(clim.WettestMonth.Month)} / {Fmt.MonthShort(clim.DriestMonth.Month)}"));
        if (t.Chunks is { } cm)
        {
            site.Children.Add(UiHelpers.KeyValue("Chunk medan", $"{cm.Placements.Count} ({cm.CachedCount} cache)"));
            site.Children.Add(UiHelpers.KeyValue("Ukuran sel", $"{t.CellMeters:0} m"));
        }
        SiteHost.Child = site;
    }

    /// <summary>Sky gradient that mirrors the current condition (clear / cloudy / rain / storm / snow, day or night).</summary>
    private static LinearGradientBrush SkyBrush(int code, bool day, bool known)
    {
        (string top, string bottom) = !known ? ("#56688A", "#2A3650")
            : !day ? (code <= 2 ? ("#25376A", "#0E1630") : ("#2E3650", "#121827"))
            : code is 0 or 1 ? ("#4C93E8", "#1E4F9C")
            : code == 2 ? ("#5A8FCB", "#2D5688")
            : code is 3 or 45 or 48 ? ("#6B7C93", "#3A475B")
            : code is >= 71 and <= 77 or 85 or 86 ? ("#9DB3C8", "#5B7189")
            : code >= 95 ? ("#4B3F63", "#211C30")
            : ("#56688A", "#2A3650");
        static Color P(string h) => Color.FromArgb(255, Convert.ToByte(h.Substring(1, 2), 16), Convert.ToByte(h.Substring(3, 2), 16), Convert.ToByte(h.Substring(5, 2), 16));
        var g = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0.3, 0), EndPoint = new Windows.Foundation.Point(0.7, 1) };
        g.GradientStops.Add(new GradientStop { Color = P(top), Offset = 0 });
        g.GradientStops.Add(new GradientStop { Color = P(bottom), Offset = 1 });
        return g;
    }

    private void BuildWeather(PlanningSession s)
    {
        Theme.Force = true;   // the weather card is always a dark, sky-coloured surface
        if (s.Weather is not { } w)
        {
            WeatherIconHost.Content = new LucideIcon(s.IsLoading ? "cloud-sun" : "cloud-off", 40, UiHelpers.Brush(UiHelpers.Hex(140, 150, 144)), 1.75);
            TempText.Text = "–";
            DescText.Text = s.IsLoading ? "Memuat cuaca…" : (s.WeatherError ?? "Cuaca tidak tersedia");
            WeatherStatsHost.Child = null; WeatherSparkHost.Child = null;
            WeatherCard.Background = SkyBrush(0, true, false); Theme.Force = null;
            OutlookHost.Child = UiHelpers.EmptyState("cloud-off", s.IsLoading ? "Memuat…" : "Prakiraan tidak tersedia", "", s.IsLoading);
            AdvisoryHost.Child = UiHelpers.EmptyState("tractor", s.IsLoading ? "Memuat…" : "Belum ada saran", "Memerlukan data prakiraan cuaca.", s.IsLoading);
            return;
        }
        var c = w.Current;
        var (tr, tg, tb) = WeatherCodes.IconTint(c.WeatherCode, c.IsDay);
        var tint = Palette.Rgb(tr, tg, tb);
        WeatherIconHost.Content = new Border
        {
            Width = 72, Height = 72, CornerRadius = new CornerRadius(36),
            Background = UiHelpers.Brush(Color.FromArgb(46, 255, 255, 255)),
            Child = new LucideIcon(w.IconName, 40, UiHelpers.Brush(Colors.White), 1.75) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        WeatherCard.Background = SkyBrush(c.WeatherCode, c.IsDay, true);
        TempText.Text = $"{c.TempC:0}°C";
        DescText.Text = $"{w.Description} · terasa seperti {Num.F(c.ApparentC)}°";

        var now = w.NowHour; var today = w.Today;
        var grid = new Grid { ColumnSpacing = 14, RowSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var items = new (string K, string V)[]
        {
            ("Kelembapan", Num.F(c.HumidityPct, "0", " %")),
            ("Angin", $"{Num.F(c.WindKmh)} km/jam {Compass.Name(c.WindDirDeg)}"),
            ("Hujan hari ini", Num.F(today?.PrecipMm ?? double.NaN, "0.#", " mm")),
            ("Peluang hujan", Num.F(today?.PrecipProbMax ?? double.NaN, "0", " %")),
            ("Indeks UV", Num.F(Math.Max(now?.Uv ?? 0, 0), "0.#")),
            ("Tekanan", Num.F(c.PressureMslHpa, "0", " hPa")),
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

        var next = w.NextHours(24);
        if (next.Count > 2)
        {
            var spark = new ChartPanel(100) { OnDark = true, AxisLabels = next.Select(h => h.Time.ToString("HH")).ToList(), LabelEvery = 6 };
            spark.TipLabels = next.Select(h => h.Time.ToString("ddd HH:mm")).ToList();
            spark.Series.Add(new ChartSeries { Name = "Suhu", Kind = SeriesKind.Area, Values = next.Select(h => h.TempC).ToArray(), Color = Colors.White, ZeroBased = false, Unit = "°C", Format = "0.0" });
            WeatherSparkHost.Child = spark;
            spark.Render();
        }
        Theme.Force = null;

        var days = new Grid { ColumnSpacing = 8 };
        for (int i = 0; i < w.Daily.Count; i++)
        {
            days.ColumnDefinitions.Add(new ColumnDefinition());
            var d = w.Daily[i];
            var col = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
            col.Children.Add(new TextBlock { Text = i == 0 ? "Hari ini" : d.Date.ToString("ddd"), FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
            var (dr, dg, db) = WeatherCodes.IconTint(d.Code, true);
            col.Children.Add(new LucideIcon(WeatherCodes.IconName(d.Code, true), 28, UiHelpers.Brush(Palette.Rgb(dr, dg, db)), 1.75) { HorizontalAlignment = HorizontalAlignment.Center });
            col.Children.Add(new TextBlock { Text = $"{Num.F(d.TMax)}° / {Num.F(d.TMin)}°", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
            var rain = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            rain.Children.Add(new LucideIcon("droplets", 12, UiHelpers.Brush(Palette.Rgb(38, 139, 210))) { VerticalAlignment = VerticalAlignment.Center });
            rain.Children.Add(new TextBlock { Text = $"{Num.F(d.PrecipMm, "0.#")} mm", FontSize = 11, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Theme.Muted) });
            col.Children.Add(rain);
            col.Children.Add(UiHelpers.HBar(double.IsNaN(d.PrecipProbMax) ? 0 : d.PrecipProbMax / 100, Palette.Rgb(38, 139, 210), 4));
            Grid.SetColumn(col, i);
            days.Children.Add(col);
        }
        OutlookHost.Child = days;

        var adv = WeatherInsights.Build(w, s.SiteClimate).OrderByDescending(a => a.Level).Take(4).ToList();
        var stack = new StackPanel { Spacing = 8 };
        foreach (var a in adv) stack.Children.Add(UiHelpers.AdvisoryRow(a, compact: true));
        AdvisoryHost.Child = stack;
    }
}
