using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Veggify.ViewModels;
using Veggify.Services;
using Veggify.Views;
using Veggify.Views.Controls;
using Windows.Graphics;
using Windows.System;
using Windows.UI;

namespace Veggify;

public sealed partial class MainWindow : Window
{
    private static readonly Color Ink = Color.FromArgb(255, 32, 33, 36);
    private static readonly Color Muted = Color.FromArgb(255, 95, 99, 104);
    private static readonly Color Selected = Color.FromArgb(255, 250, 245, 236);   // Kaggle-style cream
    private static readonly Color Hover = Color.FromArgb(255, 243, 243, 243);

    private readonly Dictionary<string, Type> _pages = new()
    {
        ["home"] = typeof(HomePage),
        ["plants"] = typeof(PlantsPage),
        ["weather"] = typeof(WeatherPage),
        ["inventory"] = typeof(InventoryPage),
        ["reports"] = typeof(ReportsPage),
        ["settings"] = typeof(SettingsPage),
    };

    private string _current = "home";
    private bool _collapsed;

    public MainWindow()
    {
        InitializeComponent();
        Title = "Veggify";
        SetupTitleBar();
        AppWindow.Resize(new SizeInt32(1480, 900));
        Navigate(_pages.ContainsKey(AppSettings.Current.StartPage) ? AppSettings.Current.StartPage : "home");
        UpdateStatus();
        AddShortcuts();
        App.Session.StatusChanged += (_, _) => UpdateStatus();
        App.Session.Updated += (_, _) => UpdateStatus();
        App.Session.WeatherUpdated += (_, _) => UpdateStatus();
        Root.Loaded += async (_, _) => await App.Session.StartupAsync();
    }

    /// <summary>
    /// Custom title bar: content runs to the top edge, so the system caption shows no app name or icon.
    /// The empty AppTitleBar strip is the drag region; Windows still draws the min/max/close buttons at its right.
    /// </summary>
    private void SetupTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        var bar = AppWindow.TitleBar;
        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        bar.ButtonForegroundColor = Ink;
        bar.ButtonInactiveForegroundColor = Muted;
        bar.ButtonHoverBackgroundColor = Hover;
        bar.ButtonHoverForegroundColor = Ink;
        bar.ButtonPressedBackgroundColor = Color.FromArgb(255, 233, 233, 233);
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
        Add((VirtualKey)0xBC, VirtualKeyModifiers.Control, () => Navigate("settings"));   // Ctrl+,
        string[] keys = { "home", "plants", "weather", "inventory", "reports" };
        for (int i = 0; i < keys.Length; i++)
        {
            string k = keys[i];
            Add((VirtualKey)((int)VirtualKey.Number1 + i), VirtualKeyModifiers.Control, () => Navigate(k));
        }
    }

    /// <summary>Lets pages (e.g. the Home hero button) switch the sidebar selection too.</summary>
    public void NavigateTo(string key) => Navigate(key);

    private void UpdateStatus()
    {
        var s = App.Session; var st = s.Chunks.Stats;
        StatusText.Text = s.Status;
        CacheText.Text = $"Chunks: {st.CachedTotal} cached · {st.Downloads} downloaded · {s.Chunks.ApiRequests} API requests";

        (string icon, string text, Color fg, Color bg) = s switch
        {
            { IsLoading: true } => ("", "Loading data…", Color.FromArgb(255, 33, 94, 150), Color.FromArgb(255, 227, 240, 252)),
            { LoadError: not null } => ("wifi-off", "Data unavailable", Color.FromArgb(255, 183, 28, 28), Color.FromArgb(255, 253, 232, 232)),
            { EstimatedChunks: > 0 } => ("triangle-alert", $"{s.EstimatedChunks} chunks estimated", Color.FromArgb(255, 160, 85, 0), Color.FromArgb(255, 255, 243, 224)),
            { HasData: true, Weather: null } => ("cloud-off", "Weather unavailable", Color.FromArgb(255, 160, 85, 0), Color.FromArgb(255, 255, 243, 224)),
            { HasData: true } => ("circle-check", "Live data", Color.FromArgb(255, 27, 94, 32), Color.FromArgb(255, 227, 241, 229)),
            _ => ("circle-alert", "Not loaded", Color.FromArgb(255, 90, 100, 94), Color.FromArgb(255, 238, 240, 238)),
        };
        bool loading = icon.Length == 0;
        StateRing.IsActive = loading;
        StateRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        StateIconHost.Content = loading ? null : new LucideIcon(icon, 16, new SolidColorBrush(fg));
        StateText.Text = text;
        StateText.Foreground = new SolidColorBrush(fg);
        StatePill.Background = new SolidColorBrush(bg);
    }

    // ----- top search: geocode with OpenStreetMap, then analyse that place -----
    private async void TopSearch_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        string q = TopSearch.Text.Trim();
        if (q.Length == 0 || App.Session.IsLoading) return;
        TopSearch.IsEnabled = false;
        try
        {
            var hit = await App.Session.SearchAsync(q);
            if (hit is null) { StatusText.Text = $"No place found for “{q}”."; return; }
            AppSettings.Current.AddRecent(q);
            Navigate("home");
            await App.Session.AnalyzeAsync(hit.Point, hit.Name, App.Session.TerrainOptions);
        }
        catch (Exception ex) { StatusText.Text = "Search failed: " + PlanningSession.Describe(ex); }
        finally { TopSearch.IsEnabled = true; }
    }

    private void Create_Click(object sender, RoutedEventArgs e) { Navigate("plants"); }

    // ----- sidebar -----
    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        _collapsed = !_collapsed;
        SidebarCol.Width = new GridLength(_collapsed ? 92 : 288);
        BrandPanel.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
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
            // UserControls don't inherit Foreground through the button template, so colour the icon explicitly.
            if (b.Content is StackPanel sp) foreach (var icon in sp.Children.OfType<LucideIcon>()) icon.Foreground = fg;
        }
    }
}
