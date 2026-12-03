using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Veggify.Models;
using Veggify.Services;
using Veggify.ViewModels;
using Veggify.Views;
using Veggify.Views.Controls;
using Windows.Graphics;
using Windows.System;
using Windows.UI;

namespace Veggify;

public sealed partial class MainWindow : Window
{
    private static Color Ink => Theme.Ink;
    private static Color Muted => Theme.Muted;
    private static Color Selected => Theme.IsDark ? Color.FromArgb(46, 214, 240, 165) : Color.FromArgb(44, 46, 125, 60);   // translucent so the sidebar photo shows through
    private static Color Hover => Color.FromArgb(Theme.IsDark ? (byte)22 : (byte)14, Ink.R, Ink.G, Ink.B);   // opacity-based hover
    private bool _wasDark = Theme.IsDark;

    private readonly Dictionary<string, Type> _pages = new()
    {
        ["home"] = typeof(HomePage),
        ["plants"] = typeof(PlantsPage),
        ["weather"] = typeof(WeatherPage),
        ["inventory"] = typeof(InventoryPage),
        ["history"] = typeof(AnalysisHistoryPage),
        ["reports"] = typeof(ReportsPage),
        ["settings"] = typeof(SettingsPage),
    };

    private string _current = "home";
    private bool _collapsed;
    private UserProfile? _profile;

    public MainWindow()
    {
        InitializeComponent();
        Title = "Veggify";
        SetupTitleBar();
        ApplyTheme();
        try { AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Veggify.ico")); } catch { }
        AppSettings.Current.Changed += () =>
        {
            if (Theme.IsDark == _wasDark) return;
            _wasDark = Theme.IsDark;
            DispatcherQueue.TryEnqueue(() => { ApplyTheme(); Navigate(_current); UpdateStatus(); });
        };
        AppWindow.Resize(new SizeInt32(1480, 900));
        Navigate(_pages.ContainsKey(AppSettings.Current.StartPage) ? AppSettings.Current.StartPage : "home");
        UpdateStatus();
        AddShortcuts();
        App.Session.StatusChanged += (_, _) => UpdateStatus();
        App.Session.Updated += (_, _) => UpdateStatus();
        App.Session.WeatherUpdated += (_, _) => UpdateStatus();
        App.Session.ProfileUpdated += async (_, _) => await LoadProfileAsync();
        Root.SizeChanged += (_, e) => ApplyResponsiveSidebar(e.NewSize.Width);
        Root.Loaded += async (_, _) =>
        {
            await LoadProfileAsync();
            await App.Session.StartupAsync();
        };
    }

    private void ApplyResponsiveSidebar(double width)
    {
        if (width < 1040 && !_collapsed) SetSidebarCollapsed(true);
        else if (width >= 1180 && _collapsed) SetSidebarCollapsed(false);
    }

    private void SetupTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
    }

    /// <summary>Applies the light/dark scheme to the window chrome and everything under Root.</summary>
    private void ApplyTheme()
    {
        Root.RequestedTheme = Theme.IsDark ? ElementTheme.Dark : ElementTheme.Light;
        SidebarBg.Opacity = Theme.IsDark ? 0.22 : 0.16;   // subtle photo wash behind the nav
        var bar = AppWindow.TitleBar;
        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        bar.ButtonForegroundColor = Ink;
        bar.ButtonInactiveForegroundColor = Muted;
        bar.ButtonHoverBackgroundColor = Theme.Hover;
        bar.ButtonHoverForegroundColor = Ink;
        bar.ButtonPressedBackgroundColor = Theme.Mint;
        bar.ButtonPressedForegroundColor = Ink;
    }

    private void AddShortcuts()
    {
        void Add(VirtualKey key, VirtualKeyModifiers mods, Action act)
        {
            var acc = new KeyboardAccelerator { Key = key, Modifiers = mods };
            acc.Invoked += (_, e) => { act(); e.Handled = true; };
            Root.KeyboardAccelerators.Add(acc);
        }
        Add(VirtualKey.K, VirtualKeyModifiers.Control, () => { TopSearch.Focus(FocusState.Keyboard); TopSearch.SelectAll(); });
        Add(VirtualKey.F5, VirtualKeyModifiers.None, async () => await App.Session.RetryAsync());
        Add((VirtualKey)0xBC, VirtualKeyModifiers.Control, () => Navigate("settings"));
        string[] keys = { "home", "plants", "weather", "inventory", "history", "reports" };
        for (int i = 0; i < keys.Length; i++)
        {
            string k = keys[i];
            Add((VirtualKey)((int)VirtualKey.Number1 + i), VirtualKeyModifiers.Control, () => Navigate(k));
        }
    }

    public void NavigateTo(string key) => Navigate(key);

    private void UpdateStatus()
    {
        var s = App.Session; var st = s.Chunks.Stats;
        StatusText.Text = s.Status;
        CacheText.Text = $"Chunk: {st.CachedTotal} cache · {st.Downloads} diunduh · {s.Chunks.ApiRequests} permintaan API";

        (string icon, string text, Color fg, Color bg) = s switch
        {
            { IsLoading: true } => ("", "Memuat data…", Color.FromArgb(255, 33, 94, 150), Color.FromArgb(255, 227, 240, 252)),
            { LoadError: not null } => ("wifi-off", "Data tidak tersedia", Color.FromArgb(255, 183, 28, 28), Color.FromArgb(255, 253, 232, 232)),
            { EstimatedChunks: > 0 } => ("triangle-alert", $"{s.EstimatedChunks} chunk estimasi", Color.FromArgb(255, 160, 85, 0), Color.FromArgb(255, 255, 243, 224)),
            { HasData: true, Weather: null } => ("cloud-off", "Cuaca tidak tersedia", Color.FromArgb(255, 160, 85, 0), Color.FromArgb(255, 255, 243, 224)),
            { HasData: true } => ("circle-check", "Data langsung", Color.FromArgb(255, 27, 94, 32), Color.FromArgb(255, 227, 241, 229)),
            _ => ("circle-alert", "Belum dimuat", Color.FromArgb(255, 90, 100, 94), Color.FromArgb(255, 238, 240, 238)),
        };
        if (Theme.IsDark) { bg = Color.FromArgb(60, fg.R, fg.G, fg.B); fg = Palette.Lerp(fg, Colors.White, 0.65); }
        bool loading = icon.Length == 0;
        StateRing.IsActive = loading;
        StateRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        StateIconHost.Content = loading ? null : new LucideIcon(icon, 16, new SolidColorBrush(fg));
        StateText.Text = text;
        StateText.Foreground = new SolidColorBrush(fg);
        StatePill.Background = new SolidColorBrush(bg);
    }

    // ----- profil pengguna terhubung ke SQLite -----
    private async Task LoadProfileAsync()
    {
        try
        {
            _profile = await App.Session.InventoryStore.GetUserProfileAsync();
            ApplyProfileDisplay();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Gagal memuat profil: " + ex.Message;
        }
    }

    private void ApplyProfileDisplay()
    {
        if (_profile is null)
        {
            UserAvatar.Initials = "PG";
            UserAvatar.DisplayName = "";
            UserNameText.Text = "Pengguna Lokal";
            UserRoleText.Text = "Profil belum diatur";
            ProfileHeaderItem.Text = "Profil belum diatur · Klik Edit Profil";
            ResetProfileItem.IsEnabled = false;
            return;
        }
        UserAvatar.Initials = _profile.Initials;
        UserAvatar.DisplayName = _profile.DisplayName;
        UserNameText.Text = _profile.DisplayName;
        string detail = string.IsNullOrWhiteSpace(_profile.FarmName)
            ? _profile.RoleOrDefault
            : $"{_profile.RoleOrDefault} · {_profile.FarmName}";
        UserRoleText.Text = detail;
        ProfileHeaderItem.Text = string.IsNullOrWhiteSpace(_profile.Location)
            ? $"{_profile.DisplayName} ({_profile.RoleOrDefault})"
            : $"{_profile.DisplayName} · {_profile.Location}";
        ResetProfileItem.IsEnabled = true;
    }

    private async void EditProfile_Click(object sender, RoutedEventArgs e) => await OpenProfileDialogAsync();
    private void ProfileHistory_Click(object sender, RoutedEventArgs e) => Navigate("history");
    private void ProfileSettings_Click(object sender, RoutedEventArgs e) => Navigate("settings");

    private async void ResetProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_profile is null) return;
        var dlg = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "Reset profil pengguna?",
            Content = $"Profil \"{_profile.DisplayName}\" akan dihapus dari penyimpanan lokal.",
            PrimaryButtonText = "Reset",
            CloseButtonText = "Batal",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            await App.Session.InventoryStore.DeleteUserProfileAsync();
            _profile = null;
            ApplyProfileDisplay();
            App.Session.NotifyProfileUpdated();
            StatusText.Text = "Profil pengguna direset.";
        }
        catch (Exception ex) { StatusText.Text = "Gagal mereset profil: " + ex.Message; }
    }

    public async Task OpenProfileDialogAsync()
    {
        var name = new TextBox { Header = "Nama lengkap *", Text = _profile?.DisplayName ?? "", MaxLength = 80, PlaceholderText = "Mis. Budi Santoso" };
        var role = new TextBox { Header = "Peran / Jabatan", Text = _profile?.Role ?? "", MaxLength = 60, PlaceholderText = "Mis. Agronomis / Pemilik Lahan" };
        var farm = new TextBox { Header = "Nama kebun / kelompok tani", Text = _profile?.FarmName ?? "", MaxLength = 100 };
        var loc = new TextBox { Header = "Wilayah / Kabupaten", Text = _profile?.Location ?? App.Session.LocationName, MaxLength = 100 };
        var email = new TextBox { Header = "Email (opsional)", Text = _profile?.Email ?? "", MaxLength = 120, PlaceholderText = "nama@contoh.id" };
        var error = new TextBlock { Foreground = new SolidColorBrush(Color.FromArgb(255, 179, 38, 30)), TextWrapping = TextWrapping.Wrap };

        UserProfile? pending = null;
        var dlg = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "Profil Pengguna",
            PrimaryButtonText = "Simpan",
            CloseButtonText = "Batal",
            DefaultButton = ContentDialogButton.Primary,
            Content = new ScrollViewer
            {
                MaxHeight = 520,
                Content = new StackPanel
                {
                    Spacing = 10, Width = 380,
                    Children = { name, role, farm, loc, email, error },
                },
            },
        };
        dlg.PrimaryButtonClick += (_, a) =>
        {
            var candidate = new UserProfile
            {
                DisplayName = name.Text.Trim(),
                Role = role.Text.Trim(),
                FarmName = farm.Text.Trim(),
                Location = loc.Text.Trim(),
                Email = email.Text.Trim(),
            };
            var problems = candidate.Validate();
            if (problems.Count > 0) { error.Text = string.Join("\n", problems); a.Cancel = true; return; }
            pending = candidate;
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary || pending is null) return;

        try
        {
            await App.Session.InventoryStore.SaveUserProfileAsync(pending);
            await LoadProfileAsync();
            App.Session.NotifyProfileUpdated();
            StatusText.Text = $"Profil \"{pending.DisplayName}\" tersimpan.";
        }
        catch (Exception ex) { StatusText.Text = "Gagal menyimpan profil: " + ex.Message; }
    }

    // ----- pencarian atas: geocode OpenStreetMap lalu analisis -----
    private async void TopSearch_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        string q = TopSearch.Text.Trim();
        if (q.Length == 0 || App.Session.IsLoading) return;
        TopSearch.IsEnabled = false;
        try
        {
            var hit = await App.Session.SearchAsync(q);
            if (hit is null) { StatusText.Text = $"Lokasi tidak ditemukan untuk \"{q}\"."; return; }
            AppSettings.Current.AddRecent(q);
            Navigate("home");
            await App.Session.AnalyzeAsync(hit.Point, hit.Name, App.Session.TerrainOptions, title: $"Analisis {hit.Name}");
        }
        catch (Exception ex) { StatusText.Text = "Pencarian gagal: " + PlanningSession.Describe(ex); }
        finally { TopSearch.IsEnabled = true; }
    }

    private async void Create_Click(object sender, RoutedEventArgs e) => await OpenNewAnalysisDialogAsync();

    /// <summary>Alur Analisis Baru terstruktur yang otomatis menyimpan hasil ke tabel AnalysisHistory SQLite.</summary>
    public async Task OpenNewAnalysisDialogAsync()
    {
        if (App.Session.IsLoading)
        {
            StatusText.Text = "Analisis sedang berjalan. Tunggu hingga selesai sebelum memulai analisis baru.";
            return;
        }

        var cfg = AppSettings.Current;
        var titleBox = new TextBox { Header = "Judul analisis *", Text = $"Analisis {App.Session.LocationName}", MaxLength = 150 };
        var catBox = new ComboBox { Header = "Kategori", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = AnalysisRecord.Categories, SelectedIndex = 0 };

        var places = new List<(string Label, GeoPoint? Point, bool IsSearch)>
        {
            ($"Lokasi aktif ({App.Session.LocationName})", App.Session.Center, false),
            ("Cari lokasi baru (OpenStreetMap)...", null, true),
        };
        foreach (var saved in cfg.Places) places.Add(($"[Tersimpan] {saved.Name}", saved.Point, false));
        foreach (var preset in Presets.All) places.Add(($"[Preset] {preset.Name}", preset.Point, false));

        var locMode = new ComboBox { Header = "Sumber lokasi", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = places.Select(p => p.Label).ToList(), SelectedIndex = 0 };
        var searchBox = new TextBox { Header = "Cari nama tempat / desa / kota", PlaceholderText = "Mis. Malang, Jawa Timur", Visibility = Visibility.Collapsed };
        locMode.SelectionChanged += (_, _) =>
        {
            int idx = Math.Clamp(locMode.SelectedIndex, 0, places.Count - 1);
            bool isSearch = places[idx].IsSearch;
            searchBox.Visibility = isSearch ? Visibility.Visible : Visibility.Collapsed;
            if (!isSearch && titleBox.Text.StartsWith("Analisis "))
            {
                string nm = idx == 0 ? App.Session.LocationName : (idx - 2 < cfg.Places.Count ? cfg.Places[idx - 2].Name : Presets.All[idx - 2 - cfg.Places.Count].Name);
                titleBox.Text = $"Analisis {nm}";
            }
        };

        var resBox = new ComboBox { Header = "Resolusi grid", HorizontalAlignment = HorizontalAlignment.Stretch };
        resBox.Items.Add("Halus · 100 m per sel");
        resBox.Items.Add("Standar · 200 m per sel");
        resBox.Items.Add("Kasar · 400 m per sel");
        resBox.SelectedIndex = Math.Max(0, TerrainOptions.CellChoices.ToList().IndexOf(cfg.CellMeters));

        var chunkSlider = new Slider { Header = "Ukuran area (chunk per sisi)", Minimum = 1, Maximum = 9, StepFrequency = 1, Value = cfg.ChunksPerSide };
        var notesBox = new TextBox { Header = "Catatan (opsional)", AcceptsReturn = true, Height = 68, TextWrapping = TextWrapping.Wrap, MaxLength = 500 };
        var error = new TextBlock { Foreground = new SolidColorBrush(Color.FromArgb(255, 179, 38, 30)), TextWrapping = TextWrapping.Wrap };

        bool confirmed = false;
        var dlg = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "Analisis Baru",
            PrimaryButtonText = "Jalankan & Simpan",
            CloseButtonText = "Batal",
            DefaultButton = ContentDialogButton.Primary,
            Content = new ScrollViewer
            {
                MaxHeight = 560,
                Content = new StackPanel
                {
                    Spacing = 10, Width = 400,
                    Children = { titleBox, catBox, locMode, searchBox, resBox, chunkSlider, notesBox, error },
                },
            },
        };
        dlg.PrimaryButtonClick += (_, a) =>
        {
            if (string.IsNullOrWhiteSpace(titleBox.Text)) { error.Text = "Judul analisis wajib diisi."; a.Cancel = true; return; }
            int idx = Math.Clamp(locMode.SelectedIndex, 0, places.Count - 1);
            if (places[idx].IsSearch && string.IsNullOrWhiteSpace(searchBox.Text)) { error.Text = "Masukkan nama lokasi yang ingin dicari."; a.Cancel = true; return; }
            confirmed = true;
        };

        if (await dlg.ShowAsync() != ContentDialogResult.Primary || !confirmed) return;

        int chosenIdx = Math.Clamp(locMode.SelectedIndex, 0, places.Count - 1);
        GeoPoint targetPoint;
        string targetName;
        if (places[chosenIdx].IsSearch)
        {
            string q = searchBox.Text.Trim();
            StatusText.Text = $"Mencari lokasi \"{q}\"...";
            try
            {
                var hit = await App.Session.SearchAsync(q);
                if (hit is null) { StatusText.Text = $"Lokasi \"{q}\" tidak ditemukan."; return; }
                cfg.AddRecent(q);
                targetPoint = hit.Point;
                targetName = hit.Name;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Pencarian lokasi gagal: " + PlanningSession.Describe(ex);
                return;
            }
        }
        else
        {
            targetPoint = places[chosenIdx].Point!.Value;
            targetName = chosenIdx == 0
                ? App.Session.LocationName
                : (chosenIdx - 2 < cfg.Places.Count ? cfg.Places[chosenIdx - 2].Name : Presets.All[chosenIdx - 2 - cfg.Places.Count].Name);
        }

        var options = new TerrainOptions(TerrainOptions.CellChoices[Math.Clamp(resBox.SelectedIndex, 0, TerrainOptions.CellChoices.Count - 1)], (int)chunkSlider.Value);
        string title = titleBox.Text.Trim();
        string category = catBox.SelectedItem as string ?? AnalysisRecord.Categories[0];
        string notes = notesBox.Text.Trim();

        Navigate("plants");
        try
        {
            await App.Session.AnalyzeAsync(targetPoint, targetName, options, title: title, category: category, notes: notes, saveToHistory: true);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Analisis gagal: " + PlanningSession.Describe(ex);
        }
    }

    // ----- sidebar -----
    private void SetSidebarCollapsed(bool collapsed)
    {
        _collapsed = collapsed;
        SidebarCol.Width = new GridLength(_collapsed ? 92 : 288);
        BrandText.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
        CreateLabel.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
        foreach (var b in NavPanel.Children.OfType<Button>().Concat(BottomNav.Children.OfType<Button>()))
            if (b.Content is StackPanel { Children.Count: > 1 } sp) sp.Children[1].Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Nav_Click(object sender, RoutedEventArgs e) => Navigate((string)((Button)sender).Tag);

    private void Nav_Enter(object sender, PointerRoutedEventArgs e)
    {
        var b = (Button)sender;
        if ((string)b.Tag != _current) b.Background = new SolidColorBrush(Hover);
    }

    private void Nav_Exit(object sender, PointerRoutedEventArgs e)
    {
        var b = (Button)sender;
        if ((string)b.Tag != _current) b.Background = new SolidColorBrush(Colors.Transparent);
    }

    private void Navigate(string key)
    {
        _current = key;
        ContentFrame.Navigate(_pages[key]);
        foreach (var b in NavPanel.Children.OfType<Button>().Concat(BottomNav.Children.OfType<Button>()))
        {
            bool selected = (string)b.Tag == key;
            b.Background = new SolidColorBrush(selected ? Selected : Colors.Transparent);
            var fg = new SolidColorBrush(selected ? Ink : Muted);
            b.Foreground = fg;
            if (b.Content is StackPanel sp) foreach (var icon in sp.Children.OfType<LucideIcon>()) icon.Foreground = fg;
        }
    }
}
