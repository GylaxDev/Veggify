using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Veggify.Models;
using Veggify.Services;
using Veggify.Views.Controls;
using Windows.UI;

namespace Veggify.Views;

public sealed partial class SettingsPage : Page
{
    private static readonly string[] Pages = { "home", "plants", "weather", "inventory", "history", "reports" };
    private static readonly string[] Sources = { "auto", "Open-Meteo", "OpenTopoData", "Open-Elevation" };
    private static readonly double[] Intervals = { 0, 10, 25, 50, 100, 250, 500 };
    private static AppSettings Cfg => AppSettings.Current;
    private bool _loading = true;

    public SettingsPage()
    {
        InitializeComponent();
        LoadValues();
        RefreshPlaces();
        RefreshStorage();
        _loading = false;
    }

    private void LoadValues()
    {
        var c = Cfg;
        StartBox.SelectedIndex = Math.Max(0, Array.IndexOf(Pages, c.StartPage));
        DarkSwitch.IsOn = c.DarkMode;
        RememberSwitch.IsOn = c.RememberLastPlace;
        DefaultPlaceText.Text = c.DefaultPlace?.Name ?? "Belum diatur";
        ResBox.SelectedIndex = Math.Max(0, TerrainOptions.CellChoices.ToList().IndexOf(c.CellMeters));
        ChunkSlider.Value = c.ChunksPerSide;
        UpdateChunkValue();
        Start3DSwitch.IsOn = c.StartIn3D;
        SuitSwitch.IsOn = c.ColourBySuitability;
        AutoExagSwitch.IsOn = c.Exaggeration <= 0;
        ExagSlider.Value = c.Exaggeration > 0 ? c.Exaggeration : 3;
        ExagSlider.IsEnabled = c.Exaggeration > 0;
        ExagValue.Text = $"{ExagSlider.Value:0.#}×";
        ContourSwitch.IsOn = c.ShowContours;
        IntervalBox.SelectedIndex = Math.Max(0, Array.IndexOf(Intervals, c.ContourInterval));
        LabelSwitch.IsOn = c.ShowLabels;
        BorderSwitch.IsOn = c.ShowChunkBorders;
        SourceBox.SelectedIndex = Math.Max(0, Array.FindIndex(Sources, s => s.Equals(c.ElevationSource, StringComparison.OrdinalIgnoreCase)));
    }

    private void UpdateChunkValue()
    {
        var o = new TerrainOptions(Cfg.CellMeters, (int)ChunkSlider.Value);
        ChunkValue.Text = $"{o.ChunksPerSide}×{o.ChunksPerSide} · persegi {o.SideKm:0.#} km";
    }

    // ---------- general ----------
    private void StartBox_Changed(object s, SelectionChangedEventArgs e) { if (_loading) return; Cfg.StartPage = Pages[Math.Max(0, StartBox.SelectedIndex)]; Cfg.Save(); }
    private void Dark_Toggled(object s, RoutedEventArgs e) { if (_loading) return; Cfg.DarkMode = DarkSwitch.IsOn; Cfg.Save(); }
    private void Remember_Toggled(object s, RoutedEventArgs e) { if (_loading) return; Cfg.RememberLastPlace = RememberSwitch.IsOn; Cfg.Save(); }
    private void UseCurrent_Click(object s, RoutedEventArgs e)
    {
        var a = App.Session;
        Cfg.DefaultPlace = new SavedPlace { Name = a.LocationName, Lat = a.Center.Latitude, Lon = a.Center.Longitude };
        Cfg.Save();
        DefaultPlaceText.Text = a.LocationName;
    }
    private void ClearDefault_Click(object s, RoutedEventArgs e) { Cfg.DefaultPlace = null; Cfg.Save(); DefaultPlaceText.Text = "Belum diatur"; }

    // ---------- terrain defaults ----------
    private void Res_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        Cfg.CellMeters = TerrainOptions.CellChoices[Math.Clamp(ResBox.SelectedIndex, 0, TerrainOptions.CellChoices.Count - 1)];
        Cfg.Save(); UpdateChunkValue();
    }
    private void Chunks_Changed(object s, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        Cfg.ChunksPerSide = (int)ChunkSlider.Value; Cfg.Save(); UpdateChunkValue();
    }
    private void Start3D_Toggled(object s, RoutedEventArgs e) { if (_loading) return; Cfg.StartIn3D = Start3DSwitch.IsOn; Cfg.Save(); }
    private void Suit_Toggled(object s, RoutedEventArgs e) { if (_loading) return; Cfg.ColourBySuitability = SuitSwitch.IsOn; Cfg.Save(); }
    private void AutoExag_Toggled(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        ExagSlider.IsEnabled = !AutoExagSwitch.IsOn;
        Cfg.Exaggeration = AutoExagSwitch.IsOn ? 0 : ExagSlider.Value; Cfg.Save();
    }
    private void Exag_Changed(object s, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;   // fires while InitializeComponent is still creating the other controls
        ExagValue.Text = $"{ExagSlider.Value:0.#}×";
        if (AutoExagSwitch.IsOn) return;
        Cfg.Exaggeration = ExagSlider.Value; Cfg.Save();
    }
    private void Contour_Toggled(object s, RoutedEventArgs e) { if (_loading) return; Cfg.ShowContours = ContourSwitch.IsOn; Cfg.Save(); }
    private void Interval_Changed(object s, SelectionChangedEventArgs e) { if (_loading) return; Cfg.ContourInterval = Intervals[Math.Clamp(IntervalBox.SelectedIndex, 0, Intervals.Length - 1)]; Cfg.Save(); }
    private void Label_Toggled(object s, RoutedEventArgs e) { if (_loading) return; Cfg.ShowLabels = LabelSwitch.IsOn; Cfg.Save(); }
    private void Border_Toggled(object s, RoutedEventArgs e) { if (_loading) return; Cfg.ShowChunkBorders = BorderSwitch.IsOn; Cfg.Save(); }

    // ---------- data sources ----------
    private void Source_Changed(object s, SelectionChangedEventArgs e) { if (_loading) return; Cfg.ElevationSource = Sources[Math.Max(0, SourceBox.SelectedIndex)]; Cfg.Save(); }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        TestButton.IsEnabled = false;
        TestResults.Children.Clear();
        var checks = new (string Name, string Url)[]
        {
            ("Open-Meteo · elevation", "https://api.open-meteo.com/v1/elevation?latitude=-8.33&longitude=113.46"),
            ("Open-Meteo · forecast", "https://api.open-meteo.com/v1/forecast?latitude=-8.33&longitude=113.46&current=temperature_2m"),
            ("Open-Meteo · climate archive", "https://archive-api.open-meteo.com/v1/archive?latitude=-8.33&longitude=113.46&start_date=2024-01-01&end_date=2024-01-02&daily=temperature_2m_max"),
            ("OpenTopoData · SRTM", "https://api.opentopodata.org/v1/srtm30m?locations=-8.33,113.46"),
            ("Open-Elevation", "https://api.open-elevation.com/api/v1/lookup?locations=-8.33,113.46"),
            ("NASA POWER · climate", "https://power.larc.nasa.gov/api/temporal/climatology/point?parameters=T2M&community=AG&longitude=113.46&latitude=-8.33&format=JSON"),
            ("MET Norway · forecast", "https://api.met.no/weatherapi/locationforecast/2.0/status"),
            ("OpenStreetMap · search", "https://nominatim.openstreetmap.org/search?q=Jember&format=json&limit=1"),
        };

        var rows = new List<(TextBlock Result, Border Dot)>();
        foreach (var c in checks)
        {
            var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Theme.Muted), VerticalAlignment = VerticalAlignment.Center };
            var res = new TextBlock { Text = "checking…", Foreground = new SolidColorBrush(Theme.Muted) };
            var g = new Grid { ColumnSpacing = 14, Padding = new Thickness(0, 6, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(dot);
            var name = new TextBlock { Text = c.Name }; Grid.SetColumn(name, 1); g.Children.Add(name);
            Grid.SetColumn(res, 2); g.Children.Add(res);
            TestResults.Children.Add(g);
            rows.Add((res, dot));
        }

        async Task One(int i)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                using var resp = await ApiClient.Shared.GetAsync(checks[i].Url, cts.Token);
                bool ok = resp.IsSuccessStatusCode;
                rows[i].Result.Text = $"HTTP {(int)resp.StatusCode} · {sw.ElapsedMilliseconds} ms" + ((int)resp.StatusCode == 429 ? " · rate limited" : "");
                rows[i].Dot.Background = new SolidColorBrush(ok ? Color.FromArgb(255, 46, 125, 50) : Color.FromArgb(255, 198, 40, 40));
            }
            catch (Exception ex)
            {
                rows[i].Result.Text = ex is TaskCanceledException or OperationCanceledException ? "timed out (15 s)" : (ex is HttpRequestException ? "unreachable" : ex.Message);
                rows[i].Dot.Background = new SolidColorBrush(Color.FromArgb(255, 198, 40, 40));
            }
        }
        await Task.WhenAll(Enumerable.Range(0, checks.Length).Select(One));
        TestButton.IsEnabled = true;
    }

    // ---------- saved places ----------
    private void RefreshPlaces()
    {
        PlacesHost.Children.Clear();
        foreach (var p in Cfg.Places.ToList())
        {
            var g = new Grid { Padding = new Thickness(0, 10, 0, 10), ColumnSpacing = 12, BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = new SolidColorBrush(Theme.Line) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new LucideIcon("star", 20, new SolidColorBrush(Color.FromArgb(255, 251, 192, 45))) { VerticalAlignment = VerticalAlignment.Center });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = p.Name, FontSize = 16 });
            text.Children.Add(new TextBlock { Text = p.Point.ToString(), FontSize = 13, Foreground = new SolidColorBrush(Theme.Muted) });
            Grid.SetColumn(text, 1); g.Children.Add(text);

            var open = new Button { CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 6, 16, 6), Content = UiHelpers.IconLabel("scan-search", "Analisis") };
            open.Click += async (_, _) =>
            {
                (App.MainWindow as Veggify.MainWindow)?.NavigateTo("home");
                try { await App.Session.AnalyzeAsync(p.Point, p.Name, App.Session.TerrainOptions, title: $"Analisis {p.Name}"); } catch { }
            };
            Grid.SetColumn(open, 2); g.Children.Add(open);
            var del = new Button { CornerRadius = new CornerRadius(18), Padding = new Thickness(12, 6, 12, 6), Content = new LucideIcon("trash-2", 16) };
            ToolTipService.SetToolTip(del, "Hapus");
            del.Click += (_, _) => { Cfg.Places.Remove(p); Cfg.Save(); RefreshPlaces(); };
            Grid.SetColumn(del, 3); g.Children.Add(del);
            PlacesHost.Children.Add(g);
        }
        NoPlacesText.Visibility = Cfg.Places.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddCurrent_Click(object s, RoutedEventArgs e)
    {
        var a = App.Session;
        if (!Cfg.IsSaved(a.Center)) Cfg.TogglePlace(a.LocationName, a.Center);
        RefreshPlaces();
    }

    // ---------- storage ----------
    private void RefreshStorage()
    {
        var dbPath = App.Session.InventoryStore.DatabasePath;
        if (File.Exists(dbPath))
        {
            long bytesDb = new FileInfo(dbPath).Length;
            DbPathText.Text = $"{dbPath} ({bytesDb / 1024.0:0.#} KB)";
        }
        else
        {
            DbPathText.Text = $"{dbPath} (belum dibuat)";
        }

        var store = App.Session.Chunks.Store;
        if (store is null) { CacheText.Text = "–"; return; }
        var (files, bytes) = store.Usage();
        CacheText.Text = $"{files} chunk · {bytes / 1024.0:0} KB";
    }

    private void ClearCache_Click(object s, RoutedEventArgs e)
    {
        App.Session.Chunks.Store?.Clear();
        App.Session.Chunks.ClearMemory();
        RefreshStorage();
    }

    private static void Launch(string path)
    {
        try { Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }); } catch { }
    }
    private void OpenFolder_Click(object s, RoutedEventArgs e) { Directory.CreateDirectory(AppSettings.DataFolder); Launch(AppSettings.DataFolder); }
    private void OpenLog_Click(object s, RoutedEventArgs e)
    {
        if (File.Exists(ApiClient.LogPath)) Launch(ApiClient.LogPath);
        else { Directory.CreateDirectory(AppSettings.DataFolder); Launch(AppSettings.DataFolder); }
    }

    private void Reset_Click(object s, RoutedEventArgs e)
    {
        Cfg.ResetToDefaults();
        _loading = true; LoadValues(); _loading = false;
    }
}
