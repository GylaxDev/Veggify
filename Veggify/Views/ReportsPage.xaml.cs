using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Veggify.Services;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Veggify.Views;

public sealed partial class ReportsPage : Page
{
    private readonly ReportBuilder _builder = new();
    private ReportDocument? _document;
    private int _version;
    private bool _ready;

    public ReportsPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => { _ready = true; await BuildAsync(); };
    }

    private ReportKind Kind => Enum.TryParse<ReportKind>((ReportType.SelectedItem as ComboBoxItem)?.Tag as string, out var k) ? k : ReportKind.Agricultural;
    private string Format => (FormatBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "pdf";

    private void Show(string message, InfoBarSeverity severity) { StatusBar.Message = message; StatusBar.Severity = severity; StatusBar.IsOpen = true; }

    private async void Options_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        RangePanel.Visibility = Kind == ReportKind.Agricultural ? Visibility.Collapsed : Visibility.Visible;
        await BuildAsync();
    }

    private async void Date_Changed(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args) { if (_ready) await BuildAsync(); }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await BuildAsync();

    private async Task<bool> BuildAsync()
    {
        int version = ++_version;
        DateTime? from = FromDate.Date?.Date, to = ToDate.Date?.Date;
        if (Kind != ReportKind.Agricultural && from is { } f && to is { } t && f > t)
        {
            Show("Tanggal \"Dari\" lebih besar daripada tanggal \"Sampai\".", InfoBarSeverity.Warning);
            _document = null; ReportBox.Text = ""; return false;
        }
        Busy.IsActive = true; SaveBtn.IsEnabled = false;
        try
        {
            bool dated = Kind != ReportKind.Agricultural;
            var doc = await _builder.BuildAsync(App.Session, Kind, dated ? from : null, dated ? to : null);
            if (version != _version) return false;
            _document = doc;
            ReportBox.Text = ReportTextRenderer.Render(doc);
            StatusBar.IsOpen = false;
            return true;
        }
        catch (Exception ex)
        {
            if (version == _version) { _document = null; ReportBox.Text = ""; Show("Laporan gagal disusun: " + ex.Message, InfoBarSeverity.Error); }
            return false;
        }
        finally { if (version == _version) { Busy.IsActive = false; SaveBtn.IsEnabled = true; } }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_document is null && !await BuildAsync()) return;
        var doc = _document!;
        string format = Format;
        try
        {
            var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = $"Veggify_{doc.FileStem}_{doc.GeneratedAt:yyyyMMdd_HHmm}" };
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
            Show($"Berhasil menyimpan {doc.Title} ({format.ToUpperInvariant()}) ke {file.Path}", InfoBarSeverity.Success);
        }
        catch (Exception ex) { Show("Laporan gagal disimpan: " + ex.Message, InfoBarSeverity.Error); }
        finally { Busy.IsActive = false; }
    }
}
