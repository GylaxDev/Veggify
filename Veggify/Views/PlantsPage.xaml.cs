using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Veggify.Models;
using Veggify.Rendering;
using Veggify.Services;
using Veggify.ViewModels;
using Veggify.Views.Controls;
using Windows.Foundation;
using Windows.System;
using Windows.UI;

namespace Veggify.Views;

public sealed partial class PlantsPage : Page
{
    private static readonly double[] Intervals = { 0, 10, 25, 50, 100, 250, 500 };

    private GeoPoint _target;
    private string _label = "";
    private int _shownVersion = -1;
    private List<CropRow> _rows = new();
    private bool _syncingSelection;
    private readonly bool _ready;
    private bool _mode3d = true, _suit;
    private string _tab = "crops";
    private readonly Dictionary<ChunkKey, Border> _cells = new();

    public PlantsPage()
    {
        InitializeComponent();
        var cfg = AppSettings.Current;
        var session = App.Session;
        _target = session.Center;
        _label = session.LocationName;

        int resIdx = Math.Max(0, TerrainOptions.CellChoices.ToList().IndexOf(session.TerrainOptions.CellMeters));
        ResBox.SelectedIndex = resIdx;
        ChunkSlider.Value = session.TerrainOptions.ChunksPerSide;
        _mode3d = cfg.StartIn3D;
        _suit = cfg.ColourBySuitability;
        IntervalBox.SelectedIndex = Math.Max(0, Array.IndexOf(Intervals, cfg.ContourInterval));
        ContourCheck.IsChecked = cfg.ShowContours;
        LabelCheck.IsChecked = cfg.ShowLabels;
        BorderCheck.IsChecked = cfg.ShowChunkBorders;
        _ready = true;
        Viewer.SetMode(_mode3d ? ViewMode.Surface3D : ViewMode.TopoMap);
        ApplyDisplay();
        StyleControls();
        UpdateEstimate();
        UpdateHint();
        UpdateStar();
        BuildChunkGrid(ChunkedTerrainProvider.PlanKeys(_target, CurrentOptions()).Keys, CurrentOptions().ChunksPerSide);

        Viewer.Hover += Viewer_Hover;
        Viewer.Rendered += (_, _) => UpdateContourInfo();

        Loaded += (_, _) =>
        {
            App.Session.Updated += OnUpdated;
            App.Session.StatusChanged += OnStatus;
            App.Session.CropSelected += OnCropSelected;
            App.Session.ChunkProgressed += OnChunk;
            OnUpdated(null, EventArgs.Empty);
        };
        Unloaded += (_, _) =>
        {
            App.Session.Updated -= OnUpdated;
            App.Session.StatusChanged -= OnStatus;
            App.Session.CropSelected -= OnCropSelected;
            App.Session.ChunkProgressed -= OnChunk;
        };
    }

    private TerrainOptions CurrentOptions() =>
        new(TerrainOptions.CellChoices[Math.Clamp(ResBox.SelectedIndex, 0, TerrainOptions.CellChoices.Count - 1)], (int)ChunkSlider.Value);

    // ---------- Session events ----------
    private void OnStatus(object? s, EventArgs e) => StatusText.Text = App.Session.Status;

    private void OnUpdated(object? s, EventArgs e)
    {
        var session = App.Session;
        PlaceLabel.Text = session.LocationName;
        CoordText.Text = session.Center.ToString();
        StatusText.Text = session.Status;
        UpdateStar();
        UpdateChunkStats();
        if (session.Terrain is null) return;

        var t = session.Terrain;
        if (_shownVersion != session.DataVersion)
        {
            _shownVersion = session.DataVersion;
            // Auto vertical exaggeration so even flat areas show some relief.
            double auto = Math.Clamp(0.25 * t.SideKm * 1000.0 / Math.Max(t.ReliefMeters, 1), 1, 10);
            double fixedExag = AppSettings.Current.Exaggeration;
            ExagSlider.Value = fixedExag > 0 ? fixedExag : Math.Round(auto, 1);
            Viewer.SetExaggeration(ExagSlider.Value);
            Viewer.SetTerrain(t);
            PaintChunkMap(t);

            _rows = session.Ranking.Select(r => new CropRow(r)).ToList();
            _syncingSelection = true;
            RankList.ItemsSource = _rows;
            RankList.SelectedItem = _rows.FirstOrDefault(r => r.Result.Crop == session.SelectedCrop);
            _syncingSelection = false;
            CropCount.Text = $"{_rows.Count(r => r.Grade is "A" or "B")} dari {_rows.Count} cocok";
        }

        var hi = t.Chunks?.Placements.MaxBy(p => p.Chunk.Mean);
        var lo = t.Chunks?.Placements.MinBy(p => p.Chunk.Mean);
        TerrainInfo.Text = $"Elevasi {t.MinElevation:0}–{t.MaxElevation:0} m (rata-rata {t.MeanElevation:0} m), relief {t.ReliefMeters:0} m\n" +
                           $"Kemiringan rata-rata {t.MeanSlopeDeg:0.0}° · {t.Size - 1}×{t.Size - 1} sel berukuran {t.CellMeters:0} m ({t.SideKm:0.#} km persegi)\n" +
                           (hi is null ? "" : $"Chunk tertinggi {hi.Chunk.Key} rata-rata {hi.Chunk.Mean:0} m · terendah {lo!.Chunk.Key} rata-rata {lo.Chunk.Mean:0} m\n") +
                           $"{session.SiteClimate?.TypeLabel} · {session.SiteClimate?.MeanTempC:0.0}°C · {session.SiteClimate?.AnnualRainMm:N0} mm/thn";
        ApplyColorizer();
        ShowDetail();
    }

    private void OnCropSelected(object? s, EventArgs e)
    {
        ApplyColorizer();
        ShowDetail();
    }

    // ---------- Chunk map ----------
    private static Color StateColor(ChunkState s) => s switch
    {
        ChunkState.Loading => UiHelpers.Hex(144, 202, 249),
        ChunkState.FromCache => UiHelpers.Hex(128, 203, 196),
        ChunkState.Downloaded => UiHelpers.Hex(129, 199, 132),
        ChunkState.Failed => UiHelpers.Hex(239, 154, 154),
        _ => UiHelpers.Hex(214, 218, 214),
    };

    private void BuildChunkGrid(IReadOnlyList<ChunkKey> keys, int k)
    {
        ChunkGrid.Children.Clear();
        ChunkGrid.RowDefinitions.Clear();
        ChunkGrid.ColumnDefinitions.Clear();
        _cells.Clear();
        for (int i = 0; i < k; i++)
        {
            ChunkGrid.RowDefinitions.Add(new RowDefinition());
            ChunkGrid.ColumnDefinitions.Add(new ColumnDefinition());
        }
        for (int i = 0; i < keys.Count; i++)   // row-major, north-west first
        {
            var cell = new Border
            {
                Margin = new Thickness(1.5), CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(StateColor(ChunkState.Queued)),
                Child = new TextBlock { FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            ToolTipService.SetToolTip(cell, $"Chunk {keys[i]}");
            Grid.SetRow(cell, i / k); Grid.SetColumn(cell, i % k);
            ChunkGrid.Children.Add(cell);
            _cells[keys[i]] = cell;
        }
    }

    private void OnChunk(object? sender, ChunkProgress p)
    {
        if (_cells.TryGetValue(p.Key, out var cell)) cell.Background = new SolidColorBrush(StateColor(p.State));
        if (p.Total > 0) Busy.Value = p.Done / (double)p.Total;
        UpdateChunkStats();
    }

    private void PaintChunkMap(TerrainGrid t)
    {
        if (t.Chunks is not { } map) return;
        var keys = map.Placements.Select(p => p.Chunk.Key).ToList();
        BuildChunkGrid(keys, map.ChunksX);
        foreach (var pl in map.Placements)
        {
            var cell = _cells[pl.Chunk.Key];
            cell.Background = new SolidColorBrush(StateColor(pl.Estimated ? ChunkState.Failed : pl.FromCache ? ChunkState.FromCache : ChunkState.Downloaded));
            if (map.ChunksX <= 5 && cell.Child is TextBlock tb) tb.Text = $"{pl.Chunk.Mean:0}";
            ToolTipService.SetToolTip(cell,
                $"Chunk {pl.Chunk.Key}\nmean {pl.Chunk.Mean:0} m · {pl.Chunk.Min:0}–{pl.Chunk.Max:0} m\n{(pl.Estimated ? "download failed: estimated from neighbours" : pl.FromCache ? "from cache" : "downloaded")}");
        }
    }

    private void UpdateChunkStats()
    {
        var m = App.Session.Chunks;
        var st = m.Stats;
        string disk = "";
        if (m.Store is { } store) { var (files, bytes) = store.Usage(); disk = $"\nDisk cache: {files} chunks · {bytes / 1024.0:0} KB"; }
        ChunkStatsText.Text = $"Cache memori {st.MemoryHits} · cache disk {st.DiskHits} · diunduh {st.Downloads} · gagal {st.Failures}\nPermintaan API sesi ini: {m.ApiRequests}" + disk;
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        App.Session.Chunks.Store?.Clear();
        App.Session.Chunks.ClearMemory();
        UpdateChunkStats();
        StatusText.Text = "Cache chunk dibersihkan. Analisis berikutnya akan mengunduh ulang seluruh data.";
    }

    private void UpdateEstimate()
    {
        if (!_ready) return;
        var o = CurrentOptions();
        EstimateText.Text = $"{o.ChunksPerSide}×{o.ChunksPerSide} chunk ({o.ChunkKm:0.##} km) = {o.SideKm:0.#} km persegi · {o.Chunks} chunk · maks {o.EstimatedRequests} permintaan API (chunk dari cache gratis)" +
                            (o.EstimatedRequests > 100 ? "\nArea luas: pemuatan pertama dapat memakan waktu sekitar satu menit." : "");
    }

    private void Chunk_OptionsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        UpdateEstimate();
        PreviewPlan();
    }

    private void Chunk_SliderChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_ready) return;
        UpdateEstimate();
        PreviewPlan();
    }

    private void PreviewPlan()
    {
        var o = CurrentOptions();
        BuildChunkGrid(ChunkedTerrainProvider.PlanKeys(_target, o).Keys, o.ChunksPerSide);
    }

    // ---------- Rendering ----------
    private void ApplyColorizer()
    {
        var session = App.Session;
        if (session.Terrain is not { } t) return;
        var gb = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        if (_suit && session.SelectedCrop is { } crop)
        {
            var scores = session.CellScores(crop);
            Viewer.SetColorizer((r, c) => Palette.ScoreColor(scores[r, c]));
            LegendCaption.Text = $"Kesesuaian untuk {crop.Name}";
            LegendMin.Text = "kurang"; LegendMax.Text = "sangat baik";
            for (int i = 0; i <= 4; i++) gb.GradientStops.Add(new GradientStop { Color = Palette.ScoreColor(i / 4.0), Offset = i / 4.0 });
        }
        else
        {
            Viewer.SetColorizer(null);
            LegendCaption.Text = "Elevasi";
            LegendMin.Text = $"{t.MinElevation:0} m"; LegendMax.Text = $"{t.MaxElevation:0} m";
            for (int i = 0; i <= 6; i++) gb.GradientStops.Add(new GradientStop { Color = Palette.FromPx(Ramps.Height(i / 6.0)), Offset = i / 6.0 });
        }
        LegendBar.Background = gb;
    }

    private void ShowDetail()
    {
        var session = App.Session;
        var res = session.SelectedResult;
        if (res is null) return;
        var c = res.Crop;

        DetailTitle.Text = $"{c.Name} ({c.LocalName}) · grade {res.Grade}";
        DetailText.Text =
            $"{res.GradeMeaning}. Faktor pembatas: {res.LimitingFactor.RuleName}.\n\n" +
            $"Elevasi: {c.Elevation.Describe("m")}\n" +
            $"Suhu: {c.Temperature.Describe("°C")}\n" +
            $"Curah hujan: {c.Rainfall.Describe("mm/thn")}\n" +
            $"Kemiringan maks: {c.MaxSlopeDeg:0}° · {c.DaysToHarvest} hari menuju panen";

        var rules = new StackPanel { Spacing = 6 };
        foreach (var o in res.Outcomes)
            rules.Children.Add(UiHelpers.BarRow($"{o.RuleName} (w {o.Weight:0.##})", o.Score, Palette.ScoreColor(o.Score), $"{o.Score:P0}", 120));
        RulesHost.Child = rules;

        var cov = session.GradeCoverage(c);
        CoverageHost.Child = UiHelpers.StackedBar(cov.OrderBy(kv => kv.Key).Select(kv => (kv.Value, Palette.GradeColor(kv.Key))).ToList(), 16);
        CoverageCaption.Text = string.Join("  ", cov.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {kv.Value:P0}"));

        var scores = session.Forecast.Select(f => f.Score).ToArray();
        var best = session.Forecast.MaxBy(f => f.Score)!;
        var chart = new ChartPanel(140) { AxisLabels = UiHelpers.MonthInitials(), YMin = 0, YMax = 1, Highlight = best.Month - 1 };
        chart.TipLabels = Enumerable.Range(1, 12).Select(Fmt.MonthFull).ToList();
        chart.Series.Add(new ChartSeries { Name = "Suitability", Kind = SeriesKind.Bars, Values = scores, Format = "P0", ColorOf = i => Palette.ScoreColor(scores[i]) });
        ForecastHost.Child = chart;
        chart.Render();
        ForecastCaption.Text = $"Bulan tanam terbaik: {Fmt.MonthFull(best.Month)} · perkiraan {best.YieldTonPerHa:0.0} t/ha (potensi {c.PotentialYieldTonPerHa:0.#} t/ha).";
    }

    // ---------- Analysis ----------
    private async Task RunAnalysisAsync()
    {
        var options = CurrentOptions();
        BuildChunkGrid(ChunkedTerrainProvider.PlanKeys(_target, options).Keys, options.ChunksPerSide);
        Busy.Value = 0;
        Busy.Visibility = Visibility.Visible;
        AnalyzeButton.IsEnabled = SearchButton.IsEnabled = HeaderAnalyze.IsEnabled = false;
        try
        {
            await App.Session.AnalyzeAsync(_target, _label, options, new Progress<string>(m => StatusText.Text = m));
        }
        catch (Exception ex) { StatusText.Text = Veggify.ViewModels.PlanningSession.Describe(ex); }
        finally
        {
            Busy.Visibility = Visibility.Collapsed;
            AnalyzeButton.IsEnabled = SearchButton.IsEnabled = HeaderAnalyze.IsEnabled = true;
            UpdateChunkStats();
        }
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e) => await RunAnalysisAsync();

    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync();

    private async void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter) await SearchAsync();
    }

    private async Task SearchAsync()
    {
        string q = SearchBox.Text.Trim();
        if (q.Length == 0) return;
        StatusText.Text = "Mencari di OpenStreetMap...";
        try
        {
            var res = await App.Session.SearchAsync(q);
            if (res is null) { StatusText.Text = "Lokasi tidak ditemukan."; return; }
            AppSettings.Current.AddRecent(q);
            _target = res.Point; _label = res.Name;
            PlaceLabel.Text = _label; CoordText.Text = _target.ToString(); UpdateStar();
            await RunAnalysisAsync();
        }
        catch (Exception ex) { StatusText.Text = "Pencarian gagal: " + ex.Message; }
    }

    private async Task GoToAsync(string name, GeoPoint point)
    {
        _target = point; _label = name;
        PlaceLabel.Text = _label; CoordText.Text = _target.ToString(); UpdateStar();
        await RunAnalysisAsync();
    }

    /// <summary>Places menu: saved places, built-in presets and recent searches.</summary>
    private void Places_Opening(object? sender, object e)
    {
        PlacesFlyout.Items.Clear();
        void Header(string text) => PlacesFlyout.Items.Add(new MenuFlyoutItem { Text = text, IsEnabled = false });
        MenuFlyoutItem Place(string name, GeoPoint p)
        {
            var it = new MenuFlyoutItem { Text = name };
            it.Click += async (_, _) => await GoToAsync(name, p);
            return it;
        }

        var cfg = AppSettings.Current;
        if (cfg.Places.Count > 0)
        {
            Header("Lokasi tersimpan");
            foreach (var p in cfg.Places) PlacesFlyout.Items.Add(Place(p.Name, p.Point));
            PlacesFlyout.Items.Add(new MenuFlyoutSeparator());
        }
        Header("Lokasi contoh");
        foreach (var p in Presets.All) PlacesFlyout.Items.Add(Place(p.Name, p.Point));
        if (cfg.RecentSearches.Count > 0)
        {
            PlacesFlyout.Items.Add(new MenuFlyoutSeparator());
            Header("Pencarian terakhir");
            foreach (var q in cfg.RecentSearches.Take(5))
            {
                var it = new MenuFlyoutItem { Text = q };
                string query = q;
                it.Click += async (_, _) => { SearchBox.Text = query; await SearchAsync(); };
                PlacesFlyout.Items.Add(it);
            }
        }
    }

    private void Star_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.TogglePlace(_label, _target);
        UpdateStar();
    }

    private void UpdateStar()
    {
        bool saved = AppSettings.Current.IsSaved(_target);
        StarIcon.Foreground = new SolidColorBrush(saved ? UiHelpers.Hex(251, 192, 45) : UiHelpers.Hex(95, 99, 104));
        ToolTipService.SetToolTip(StarButton, saved ? "Hapus dari lokasi tersimpan" : "Simpan lokasi ini");
    }

    // ---------- Tabs and segmented switches ----------
    private static void Select(Button b, bool on)
    {
        b.Background = new SolidColorBrush(on ? UiHelpers.Hex(31, 31, 31) : Colors.Transparent);
        b.Foreground = new SolidColorBrush(on ? Colors.White : UiHelpers.Hex(95, 99, 104));
    }

    private void StyleControls()
    {
        Select(Seg3D, _mode3d); Select(SegMap, !_mode3d);
        Select(SegElev, !_suit); Select(SegSuit, _suit);
        Select(TabCrops, _tab == "crops"); Select(TabArea, _tab == "area"); Select(TabTerrain, _tab == "terrain");
        CropsPanel.Visibility = _tab == "crops" ? Visibility.Visible : Visibility.Collapsed;
        AreaPanel.Visibility = _tab == "area" ? Visibility.Visible : Visibility.Collapsed;
        TerrainPanel.Visibility = _tab == "terrain" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Tab_Click(object sender, RoutedEventArgs e)
    {
        _tab = (string)((Button)sender).Tag;
        StyleControls();
    }

    private void Seg_Click(object sender, RoutedEventArgs e)
    {
        switch ((string)((Button)sender).Tag)
        {
            case "3d": case "map":
                _mode3d = (string)((Button)sender).Tag == "3d";
                Viewer.SetMode(_mode3d ? ViewMode.Surface3D : ViewMode.TopoMap);
                HoverCard.Visibility = Visibility.Collapsed;
                UpdateHint();
                break;
            case "elev": case "suit":
                _suit = (string)((Button)sender).Tag == "suit";
                ApplyColorizer();
                break;
        }
        StyleControls();
    }

    // ---------- Display controls ----------
    private void UpdateHint() =>
        ToolTipService.SetToolTip(HintButton, Viewer.Mode == ViewMode.Surface3D
            ? "Seret untuk memutar · klik kanan untuk geser · gulir untuk zoom · klik ganda untuk reset"
            : "Seret untuk geser · gulir untuk zoom · arahkan kursor untuk elevasi · klik ganda untuk reset");

    private void Exag_Changed(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_ready) return;
        Viewer.SetExaggeration(e.NewValue);
    }

    private void Display_Changed(object sender, RoutedEventArgs e) => ApplyDisplay();
    private void Display_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyDisplay();

    private void ApplyDisplay()
    {
        if (!_ready) return;
        ApplyColorizer();
        Viewer.SetLabels(LabelCheck.IsChecked == true);
        Viewer.SetChunkBorders(BorderCheck.IsChecked == true);
        Viewer.SetContours(ContourCheck.IsChecked == true, Intervals[Math.Clamp(IntervalBox.SelectedIndex, 0, Intervals.Length - 1)]);
    }

    private void ResetView_Click(object sender, RoutedEventArgs e) => Viewer.ResetView();

    private void UpdateContourInfo()
    {
        if (Viewer.Stats is not { } st || Viewer.Terrain is null) { ContourInfo.Text = ""; return; }
        ContourInfo.Text = ContourCheck.IsChecked == true
            ? $"Kontur tiap {st.ContourInterval:0} m · indeks tiap {st.ContourInterval * 5:0} m · {st.ContourPolylines} garis"
            : "Kontur nonaktif";
    }

    private void Viewer_Hover(object? sender, PickInfo? p)
    {
        if (p is null) { HoverCard.Visibility = Visibility.Collapsed; return; }
        HoverCard.Visibility = Visibility.Visible;
        string aspect = double.IsNaN(p.AspectDeg) ? "datar" : "menghadap " + Compass.Name(p.AspectDeg);
        HoverText.Text = $"{p.ElevationM:0} m · lereng {p.SlopeDeg:0.0}° · {aspect}" + (p.Chunk is { } k ? $"\nchunk {k}" : "");
    }

    private void Rank_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection || RankList.SelectedItem is not CropRow row) return;
        App.Session.SelectCrop(row.Result.Crop);
    }
}
