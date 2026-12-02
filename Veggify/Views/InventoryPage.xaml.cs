using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Veggify.Models;
using Veggify.Services;

namespace Veggify.Views;

public sealed partial class InventoryPage : Page
{
    private readonly InventoryDatabase _db = App.Session.InventoryStore;
    private bool _ready;
    private int _itemsVersion, _historyVersion;
    private List<InventoryItem> _allItems = new();

    public InventoryPage()
    {
        InitializeComponent();
        CategoryFilter.Items.Add(new ComboBoxItem { Content = "Semua kategori", Tag = "" });
        foreach (var c in InventoryItem.Categories)
            CategoryFilter.Items.Add(new ComboBoxItem { Content = InventoryItem.CategoryLabel(c), Tag = c });
        CategoryFilter.SelectedIndex = 0;
        Loaded += async (_, _) => { _ready = true; await LoadItemsAsync(); };
    }

    private InventoryItem? Selected => ItemsList.SelectedItem as InventoryItem;

    // ------------------------------------------------------------------ status

    private void Show(string message, InfoBarSeverity severity)
    {
        StatusBar.Message = message; StatusBar.Severity = severity; StatusBar.IsOpen = true;
    }

    private void Fail(Exception ex) => Show(ex is InventoryException ? ex.Message : "Galat tak terduga: " + ex.Message, InfoBarSeverity.Error);

    // ------------------------------------------------------------------ tampilan stok

    private async Task LoadItemsAsync()
    {
        int version = ++_itemsVersion;
        Busy.IsActive = true; EmptyText.Visibility = Visibility.Collapsed;
        try
        {
            string? cat = (CategoryFilter.SelectedItem as ComboBoxItem)?.Tag as string is { Length: > 0 } c ? c : null;
            var items = await _db.GetItemsAsync(SearchBox.Text, cat, LowOnly.IsChecked == true);
            if (version != _itemsVersion) return;
            long? keep = Selected?.Id;
            ItemsList.ItemsSource = items;
            if (keep is { } id) ItemsList.SelectedItem = items.FirstOrDefault(i => i.Id == id);
            bool filtered = !string.IsNullOrWhiteSpace(SearchBox.Text) || cat is not null || LowOnly.IsChecked == true;
            EmptyText.Text = filtered ? "Tidak ada barang yang cocok dengan filter saat ini." : "Belum ada barang inventaris. Klik \"Tambah barang\" untuk membuat data pertama.";
            EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            _allItems = await _db.GetItemsAsync();
            TotalText.Text = $"Total nilai stok: {Fmt.Money(_allItems.Sum(i => i.TotalValue))}  ·  {_allItems.Count(i => i.IsLowStock)} barang stok rendah";
            RefreshHistoryItemFilter();
            UpdateButtons();
        }
        catch (Exception ex) { Fail(ex); }
        finally { if (version == _itemsVersion) Busy.IsActive = false; }
    }

    private void UpdateButtons() => EditBtn.IsEnabled = InBtn.IsEnabled = OutBtn.IsEnabled = DeleteBtn.IsEnabled = Selected is not null;

    private void ItemsList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private async void Filter_Changed(object sender, object e) { if (_ready) await LoadItemsAsync(); }

    private async void AddItem_Click(object sender, RoutedEventArgs e)
    {
        var item = await ItemDialogAsync(null);
        if (item is null) return;
        try
        {
            await _db.AddItemAsync(item);
            Show($"\"{item.ItemName}\" berhasil ditambahkan.", InfoBarSeverity.Success);
            await LoadItemsAsync(); await LoadHistoryIfVisibleAsync();
        }
        catch (Exception ex) { Fail(ex); }
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } current) return;
        var edited = await ItemDialogAsync(current);
        if (edited is null) return;
        try
        {
            await _db.UpdateItemAsync(edited);
            Show($"\"{edited.ItemName}\" berhasil diperbarui.", InfoBarSeverity.Success);
            await LoadItemsAsync();
        }
        catch (Exception ex) { Fail(ex); await LoadItemsAsync(); }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        var dlg = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Hapus barang?", PrimaryButtonText = "Hapus", CloseButtonText = "Batal", DefaultButton = ContentDialogButton.Close,
            Content = $"\"{item.ItemName}\" akan dihapus dari inventaris. Riwayat transaksinya tetap disimpan di riwayat.",
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            await _db.DeleteItemAsync(item.Id);
            Show($"\"{item.ItemName}\" berhasil dihapus.", InfoBarSeverity.Success);
        }
        catch (Exception ex) { Fail(ex); }
        await LoadItemsAsync();
    }

    private async void StockIn_Click(object sender, RoutedEventArgs e) => await MoveAsync(InventoryTransaction.In);
    private async void StockOut_Click(object sender, RoutedEventArgs e) => await MoveAsync(InventoryTransaction.Out);

    private async Task MoveAsync(string type)
    {
        if (Selected is not { } item) return;
        bool isIn = type == InventoryTransaction.In;
        var qty = new NumberBox { Header = $"Jumlah ({item.Unit})", Value = 1, Minimum = 0, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        var notes = new TextBox { Header = "Catatan (opsional)", MaxLength = 200 };
        var error = ErrorText();
        var dlg = Dialog(isIn ? $"Stok masuk - {item.ItemName}" : $"Stok keluar - {item.ItemName}", "Simpan", new StackPanel
        {
            Spacing = 10, Width = 360,
            Children = { new TextBlock { Text = $"Stok saat ini: {item.Quantity:N2} {item.Unit}", Foreground = Brush(95, 99, 104) }, qty, notes, error },
        });
        dlg.PrimaryButtonClick += (_, a) =>
        {
            if (double.IsNaN(qty.Value) || qty.Value <= 0) { error.Text = "Jumlah harus lebih dari nol."; a.Cancel = true; }
            else if (!isIn && qty.Value > item.Quantity + 1e-9) { error.Text = $"Stok tidak mencukupi: hanya tersedia {item.Quantity:N2} {item.Unit}."; a.Cancel = true; }
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            await _db.RecordTransactionAsync(item.Id, type, qty.Value, notes.Text);
            Show($"{(isIn ? "Stok masuk" : "Stok keluar")} sebanyak {qty.Value:N2} {item.Unit} untuk \"{item.ItemName}\" berhasil dicatat.", InfoBarSeverity.Success);
        }
        catch (Exception ex) { Fail(ex); }
        await LoadItemsAsync(); await LoadHistoryIfVisibleAsync();
    }

    private async Task<InventoryItem?> ItemDialogAsync(InventoryItem? existing)
    {
        var name = new TextBox { Header = "Nama barang *", Text = existing?.ItemName ?? "", MaxLength = 120 };
        var catItems = InventoryItem.Categories.Select(c => new ComboBoxItem { Content = InventoryItem.CategoryLabel(c), Tag = c }).ToList();
        var category = new ComboBox { Header = "Kategori *", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = catItems };
        category.SelectedItem = catItems.FirstOrDefault(x => (string)x.Tag == (existing?.Category ?? InventoryItem.Categories[0])) ?? catItems[0];

        var desc = new TextBox { Header = "Deskripsi (opsional)", Text = existing?.Description ?? "", AcceptsReturn = true, Height = 72, TextWrapping = TextWrapping.Wrap };
        var unit = new TextBox { Header = "Satuan * (kg, g, L, pcs...)", Text = existing?.Unit ?? "kg", MaxLength = 20 };
        var qty = new NumberBox { Header = "Jumlah awal", Value = existing?.Quantity ?? 0, Minimum = 0, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, IsEnabled = existing is null };
        var price = new NumberBox { Header = "Harga satuan (Rp)", Value = existing?.UnitPrice ?? 0, Minimum = 0 };
        var min = new NumberBox { Header = "Stok minimum (peringatan stok rendah)", Value = existing?.MinimumStock ?? 0, Minimum = 0 };
        var error = ErrorText();
        var panel = new StackPanel { Spacing = 10, Width = 380, Children = { name, category, desc, unit, qty, price, min, error } };
        if (existing is not null) panel.Children.Insert(5, new TextBlock { Text = $"Stok saat ini: {existing.Quantity:N2} {existing.Unit} (ubah lewat Stok masuk / Stok keluar)", FontSize = 12, Foreground = Brush(95, 99, 104), TextWrapping = TextWrapping.Wrap });
        panel.Children.Remove(qty); if (existing is null) panel.Children.Insert(4, qty);

        InventoryItem? result = null;
        var dlg = Dialog(existing is null ? "Tambah barang inventaris" : "Ubah barang inventaris", "Simpan", new ScrollViewer { Content = panel, MaxHeight = 520 });
        dlg.PrimaryButtonClick += (_, a) =>
        {
            if (double.IsNaN(qty.Value) || double.IsNaN(price.Value) || double.IsNaN(min.Value)) { error.Text = "Masukkan angka yang valid di setiap kolom numerik."; a.Cancel = true; return; }
            var candidate = new InventoryItem
            {
                Id = existing?.Id ?? 0,
                ItemName = name.Text.Trim(),
                Category = (category.SelectedItem as ComboBoxItem)?.Tag as string ?? "",
                Description = desc.Text.Trim(),
                Quantity = existing?.Quantity ?? qty.Value,
                Unit = unit.Text.Trim(),
                UnitPrice = price.Value,
                MinimumStock = min.Value,
            };
            var problems = candidate.Validate();
            if (problems.Count > 0) { error.Text = string.Join("\n", problems); a.Cancel = true; return; }
            result = candidate;
        };
        await dlg.ShowAsync();
        return result;
    }

    private ContentDialog Dialog(string title, string primary, object content) => new()
    {
        XamlRoot = XamlRoot, Title = title, PrimaryButtonText = primary, CloseButtonText = "Batal", DefaultButton = ContentDialogButton.Primary, Content = content,
    };

    private static TextBlock ErrorText() => new() { Foreground = Brush(179, 38, 30), TextWrapping = TextWrapping.Wrap };
    private static Microsoft.UI.Xaml.Media.SolidColorBrush Brush(byte r, byte g, byte b) => new(Windows.UI.Color.FromArgb(255, r, g, b));

    // ------------------------------------------------------------------ tampilan riwayat transaksi

    private void ViewBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        bool history = ViewBar.SelectedItem == HistoryTab;
        StockView.Visibility = history ? Visibility.Collapsed : Visibility.Visible;
        HistoryView.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
        if (history) _ = LoadHistoryAsync();
    }

    private Task LoadHistoryIfVisibleAsync() => HistoryView.Visibility == Visibility.Visible ? LoadHistoryAsync() : Task.CompletedTask;

    private bool _updatingHistoryItems;
    private void RefreshHistoryItemFilter()
    {
        long? keep = (HistoryItem.SelectedItem as InventoryItem)?.Id;
        _updatingHistoryItems = true;
        HistoryItem.ItemsSource = _allItems;
        HistoryItem.DisplayMemberPath = nameof(InventoryItem.ItemName);
        HistoryItem.SelectedItem = keep is { } id ? _allItems.FirstOrDefault(i => i.Id == id) : null;
        _updatingHistoryItems = false;
    }

    private async void History_Changed(object sender, SelectionChangedEventArgs e) { if (_ready && !_updatingHistoryItems) await LoadHistoryAsync(); }
    private async void History_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args) { if (_ready) await LoadHistoryAsync(); }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        _ready = false;
        HistoryItem.SelectedItem = null; HistoryType.SelectedIndex = 0; FromDate.Date = null; ToDate.Date = null;
        _ready = true;
        _ = LoadHistoryAsync();
    }

    private async Task LoadHistoryAsync()
    {
        int version = ++_historyVersion;
        HistoryBusy.IsActive = true; HistoryEmpty.Visibility = Visibility.Collapsed;
        try
        {
            DateTime? from = FromDate.Date?.Date, to = ToDate.Date?.Date;
            if (from is { } f && to is { } t && f > t) { Show("Tanggal \"Dari\" lebih besar daripada tanggal \"Sampai\".", InfoBarSeverity.Warning); HistoryList.ItemsSource = null; return; }
            string type = (HistoryType.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            var list = await _db.GetTransactionsAsync(new TransactionFilter((HistoryItem.SelectedItem as InventoryItem)?.Id, type.Length == 0 ? null : type, from, to));
            if (version != _historyVersion) return;
            HistoryList.ItemsSource = list;
            HistoryEmpty.Text = "Tidak ada transaksi yang cocok dengan filter saat ini.";
            HistoryEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) { Fail(ex); }
        finally { if (version == _historyVersion) HistoryBusy.IsActive = false; }
    }
}
