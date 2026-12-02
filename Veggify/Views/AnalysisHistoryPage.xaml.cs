using System.Text;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Veggify.Models;
using Veggify.Services;
using Veggify.ViewModels;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Veggify.Views;

public sealed partial class AnalysisHistoryPage : Page
{
    private const string AllCategories = "Semua kategori";
    private const string AllStatuses = "Semua status";

    /// <summary>Dipakai halaman Beranda untuk membuka rekaman tertentu langsung saat navigasi.</summary>
    public static long? PendingOpenId { get; set; }

    private readonly InventoryDatabase _db = App.Session.InventoryStore;
    private readonly ReportBuilder _builder = new();
    private bool _ready;
    private int _version;

    public AnalysisHistoryPage()
    {
        InitializeComponent();
        CategoryFilter.Items.Add(AllCategories);
        foreach (var c in AnalysisRecord.Categories) CategoryFilter.Items.Add(c);
        CategoryFilter.SelectedIndex = 0;

        StatusFilter.Items.Add(AllStatuses);
        foreach (var s in AnalysisRecord.Statuses) StatusFilter.Items.Add(s);
        StatusFilter.SelectedIndex = 0;

        SizeChanged += (_, e) => ApplyResponsiveLayout(e.NewSize.Width);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private AnalysisRecord? Selected => HistoryList.SelectedItem as AnalysisRecord;

    private void ApplyResponsiveLayout(double width)
    {
        bool stacked = width > 0 && width < 900;
        if (stacked)
        {
            ListCol.Width = new GridLength(1, GridUnitType.Star);
            DetailCol.Width = new GridLength(0);
            BodyGrid.RowDefinitions[0].Height = new GridLength(300);
            BodyGrid.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
            Grid.SetRow(DetailCard, 1); Grid.SetColumn(DetailCard, 0);
        }
        else
        {
            ListCol.Width = new GridLength(1.1, GridUnitType.Star);
            DetailCol.Width = new GridLength(1.2, GridUnitType.Star);
            BodyGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
            BodyGrid.RowDefinitions[1].Height = GridLength.Auto;
            Grid.SetRow(DetailCard, 0); Grid.SetColumn(DetailCard, 1);
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.Session.HistoryUpdated += OnHistoryUpdated;
        _ready = true;
        await LoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.Session.HistoryUpdated -= OnHistoryUpdated;
    }

    private async void OnHistoryUpdated(object? sender, EventArgs e) => await LoadAsync();

    private void Show(string message, InfoBarSeverity severity)
    {
        StatusBar.Message = message;
        StatusBar.Severity = severity;
        StatusBar.IsOpen = true;
    }

    private async Task LoadAsync()
    {
        int version = ++_version;
        Busy.IsActive = true;
        EmptyText.Visibility = Visibility.Collapsed;
        try
        {
            DateTime? from = FromDate.Date?.Date, to = ToDate.Date?.Date;
            if (from is { } f && to is { } t && f > t)
            {
                Show("Tanggal \"Dari\" lebih besar daripada tanggal \"Sampai\".", InfoBarSeverity.Warning);
                HistoryList.ItemsSource = null;
                CountText.Text = "";
                return;
            }
            string? cat = CategoryFilter.SelectedItem as string is { } c && c != AllCategories ? c : null;
            string? status = StatusFilter.SelectedItem as string is { } st && st != AllStatuses ? st : null;
            var filter = new AnalysisFilter(SearchBox.Text, cat, status, from, to);

            var list = await _db.GetAnalysesAsync(filter);
            if (version != _version) return;

            long? targetId = PendingOpenId ?? Selected?.Id;
            PendingOpenId = null;

            HistoryList.ItemsSource = list;
            CountText.Text = $"{list.Count} rekaman";
            bool hasFilter = !string.IsNullOrWhiteSpace(SearchBox.Text) || cat is not null || status is not null || from is not null || to is not null;
            EmptyText.Text = hasFilter
                ? "Tidak ada riwayat analisis yang cocok dengan filter saat ini."
                : "Belum ada riwayat analisis tersimpan. Klik \"Analisis Baru\" untuk memulai dan menyimpan hasil secara otomatis.";
            EmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (targetId is { } id) HistoryList.SelectedItem = list.FirstOrDefault(r => r.Id == id);
            else if (list.Count > 0) HistoryList.SelectedIndex = 0;
            RenderDetail();
        }
        catch (Exception ex) { Show("Gagal memuat riwayat analisis: " + ex.Message, InfoBarSeverity.Error); }
        finally { if (version == _version) Busy.IsActive = false; }
    }

    private async void Filter_Changed(object sender, object e) { if (_ready) await LoadAsync(); }
    private async void Date_Changed(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args) { if (_ready) await LoadAsync(); }

    private void ClearFilter_Click(object sender, RoutedEventArgs e)
    {
        _ready = false;
        SearchBox.Text = "";
        CategoryFilter.SelectedIndex = 0;
        StatusFilter.SelectedIndex = 0;
        FromDate.Date = null;
        ToDate.Date = null;
        _ready = true;
        _ = LoadAsync();
    }

    private void HistoryList_SelectionChanged(object sender, SelectionChangedEventArgs e) => RenderDetail();

    private void RenderDetail()
    {
        DetailHost.Children.Clear();
        if (Selected is not { } rec)
        {
            ActionPanel.Visibility = Visibility.Collapsed;
            DetailHost.Children.Add(new TextBlock
            {
                Text = "Pilih salah satu riwayat analisis di sebelah kiri untuk melihat detail lengkap, membuka ulang lokasi, atau mengekspor hasil.",
                Foreground = UiHelpers.Brush(UiHelpers.Hex(95, 99, 104)),
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        ActionPanel.Visibility = Visibility.Visible;
        DetailHost.Children.Add(new TextBlock { Text = rec.Title, FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        DetailHost.Children.Add(new TextBlock { Text = $"{rec.DateText} · {rec.Category} · Status: {rec.Status}", FontSize = 13, Foreground = UiHelpers.Brush(UiHelpers.Hex(95, 99, 104)), TextWrapping = TextWrapping.Wrap });

        DetailHost.Children.Add(SectionCard("Lokasi & Konfigurasi", new[]
        {
            ("Lokasi", rec.LocationName),
            ("Koordinat", rec.CoordsText),
            ("Resolusi / Grid", $"{rec.ChunksPerSide}×{rec.ChunksPerSide} chunk ({rec.CellMeters} m/sel)"),
            ("Elevasi rata-rata", $"{rec.MeanElevation:0} m"),
            ("Suhu & curah hujan", $"{rec.MeanTempC:0.0} °C · {rec.AnnualRainMm:N0} mm/thn"),
        }));

        var snap = rec.TryParseSnapshot();
        if (snap is not null)
        {
            if (snap.Climate is { } cl)
            {
                DetailHost.Children.Add(SectionCard("Ringkasan Iklim", new[]
                {
                    ("Tipe iklim", cl.TypeLabel),
                    ("Bulan kering", $"{cl.DryMonths} bulan"),
                    ("Terpanas / terdingin", $"{cl.WarmestMonth} / {cl.CoolestMonth}"),
                    ("Terbasah / terkering", $"{cl.WettestMonth} / {cl.DriestMonth}"),
                }));
            }
            if (snap.Weather is { } w)
            {
                DetailHost.Children.Add(SectionCard($"Cuaca Saat Analisis ({w.ObservedAt:yyyy-MM-dd HH:mm})", new[]
                {
                    ("Kondisi", $"{w.Description}, {Num.F(w.TempC, "0.0")} °C"),
                    ("Kelembapan / Angin", $"{Num.F(w.HumidityPct)} % · {Num.F(w.WindKmh)} km/jam {w.WindDir}"),
                    ("Neraca air 7 hari", $"Hujan {w.Rain7Mm:0} mm · ET0 {w.Et07Mm:0} mm · Selisih {w.WaterBalance7Mm:+0;-0} mm"),
                }));
            }
            if (snap.Ranking.Count > 0)
            {
                var pairs = snap.Ranking.Take(5).Select((r, idx) =>
                    ($"{idx + 1}. {r.CropName}", $"Grade {r.Grade} ({r.Score:P0}) · {r.LimitingFactor}")).ToArray();
                DetailHost.Children.Add(SectionCard("5 Tanaman Teratas", pairs));
            }
            if (snap.Finance is { } fin)
            {
                DetailHost.Children.Add(SectionCard($"Estimasi Ekonomi ({fin.CropName} · 1 ha)", new[]
                {
                    ("Estimasi hasil panen", $"{fin.YieldTonPerHa:0.0} t/ha/siklus"),
                    ("Pendapatan / siklus (est.)", Fmt.Money(fin.RevenuePerCycle)),
                    ("Biaya / siklus (est.)", Fmt.Money(fin.CostPerCycle)),
                    ("Laba / tahun (est.)", Fmt.Money(fin.ProfitPerYear)),
                    ("ROI / siklus (est.)", $"{fin.Roi:P0}"),
                }));
            }
        }
        else
        {
            DetailHost.Children.Add(SectionCard("Ringkasan Hasil", new[]
            {
                ("Tanaman terbaik", rec.CropSummary),
                ("Estimasi laba / tahun", rec.ProfitText),
            }));
        }

        if (!string.IsNullOrWhiteSpace(rec.Notes))
        {
            DetailHost.Children.Add(SectionCard("Catatan", new[] { ("Catatan", rec.Notes) }));
        }
    }

    private static UIElement SectionCard(string title, IEnumerable<(string K, string V)> rows)
    {
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.Brush(UiHelpers.Hex(31, 81, 48)) });
        foreach (var (k, v) in rows) stack.Children.Add(UiHelpers.KeyValue(k, v));
        return new Border
        {
            Background = UiHelpers.Brush(UiHelpers.Hex(247, 247, 247)),
            BorderBrush = UiHelpers.Brush(UiHelpers.Hex(227, 227, 227)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 10, 14, 10),
            Child = stack,
        };
    }

    private async void NewAnalysis_Click(object sender, RoutedEventArgs e)
    {
        if (App.MainWindow is MainWindow mw) await mw.OpenNewAnalysisDialogAsync();
    }

    private async void Reopen_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } rec) return;
        (App.MainWindow as MainWindow)?.NavigateTo("plants");
        try
        {
            await App.Session.AnalyzeAsync(
                new GeoPoint(rec.Latitude, rec.Longitude),
                rec.LocationName,
                new TerrainOptions(rec.CellMeters, rec.ChunksPerSide),
                saveToHistory: false);
        }
        catch (Exception ex) { Show("Gagal membuka ulang analisis: " + PlanningSession.Describe(ex), InfoBarSeverity.Error); }
    }

    private async void EditMeta_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } rec) return;
        var titleBox = new TextBox { Header = "Judul analisis *", Text = rec.Title, MaxLength = 150 };
        var catBox = new ComboBox { Header = "Kategori", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = AnalysisRecord.Categories, SelectedItem = rec.Category };
        if (catBox.SelectedItem is null) catBox.SelectedIndex = 0;
        var notesBox = new TextBox { Header = "Catatan", Text = rec.Notes, AcceptsReturn = true, Height = 80, TextWrapping = TextWrapping.Wrap, MaxLength = 500 };
        var error = new TextBlock { Foreground = UiHelpers.Brush(UiHelpers.Hex(179, 38, 30)), TextWrapping = TextWrapping.Wrap };

        bool ok = false;
        var dlg = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Ubah Informasi Analisis",
            PrimaryButtonText = "Simpan",
            CloseButtonText = "Batal",
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel { Spacing = 10, Width = 380, Children = { titleBox, catBox, notesBox, error } },
        };
        dlg.PrimaryButtonClick += (_, a) =>
        {
            if (string.IsNullOrWhiteSpace(titleBox.Text)) { error.Text = "Judul analisis wajib diisi."; a.Cancel = true; return; }
            ok = true;
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary || !ok) return;

        try
        {
            await _db.UpdateAnalysisMetaAsync(rec.Id, titleBox.Text, catBox.SelectedItem as string ?? rec.Category, notesBox.Text);
            App.Session.NotifyHistoryUpdated();
            Show("Informasi analisis berhasil diperbarui.", InfoBarSeverity.Success);
            await LoadAsync();
        }
        catch (Exception ex) { Show("Gagal memperbarui analisis: " + ex.Message, InfoBarSeverity.Error); }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } rec) return;
        var dlg = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Hapus riwayat analisis?",
            Content = $"Rekaman \"{rec.Title}\" akan dihapus permanen dari database.",
            PrimaryButtonText = "Hapus",
            CloseButtonText = "Batal",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            await _db.DeleteAnalysisAsync(rec.Id);
            App.Session.NotifyHistoryUpdated();
            Show($"Riwayat \"{rec.Title}\" berhasil dihapus.", InfoBarSeverity.Success);
            await LoadAsync();
        }
        catch (Exception ex) { Show("Gagal menghapus riwayat: " + ex.Message, InfoBarSeverity.Error); }
    }

    private async void ExportPdf_Click(object sender, RoutedEventArgs e) => await ExportSelectedAsync("pdf");
    private async void ExportTxt_Click(object sender, RoutedEventArgs e) => await ExportSelectedAsync("txt");
    private async void ExportCsv_Click(object sender, RoutedEventArgs e) => await ExportSelectedAsync("csv");

    private async Task ExportSelectedAsync(string format)
    {
        if (Selected is not { } rec) return;
        try
        {
            var doc = _builder.BuildFromRecord(rec);
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"Veggify_{doc.FileStem}_{rec.CreatedAt:yyyyMMdd_HHmm}",
            };
            picker.FileTypeChoices.Add(format switch { "txt" => "Teks Biasa", "csv" => "Spreadsheet CSV", _ => "Dokumen PDF" }, new List<string> { "." + format });
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
            var file = await picker.PickSaveFileAsync();
            if (file is null) { Show("Ekspor dibatalkan.", InfoBarSeverity.Informational); return; }

            Busy.IsActive = true;
            byte[] bytes = await Task.Run(() => format switch
            {
                "txt" => new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(ReportTextRenderer.Render(doc))).ToArray(),
                "csv" => new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(ReportCsvRenderer.Render(doc))).ToArray(),
                _ => PdfReportExporter.Render(doc),
            });
            await File.WriteAllBytesAsync(file.Path, bytes);
            Show($"Berhasil mengekspor ke {file.Path}", InfoBarSeverity.Success);
        }
        catch (Exception ex) { Show("Gagal mengekspor analisis: " + ex.Message, InfoBarSeverity.Error); }
        finally { Busy.IsActive = false; }
    }
}
