using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Veggify.Services;
using Veggify.Views.Controls;
using Windows.UI;

namespace Veggify.Views;

public static class UiHelpers
{
    public static UIElement Bars(IReadOnlyList<double> values, IReadOnlyList<string> labels, double max,
                                 Func<int, Color> colorOf, double height = 100)
    {
        var g = new Grid { Height = height + 18, ColumnSpacing = 4 };
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < values.Count; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var bar = new Rectangle
            {
                Height = Math.Max(2, values[i] / Math.Max(max, 1e-6) * height),
                VerticalAlignment = VerticalAlignment.Bottom,
                RadiusX = 3, RadiusY = 3,
                Fill = new SolidColorBrush(colorOf(i)),
            };
            Grid.SetColumn(bar, i);
            g.Children.Add(bar);
            var lbl = new TextBlock { Text = labels[i], FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)) };
            Grid.SetColumn(lbl, i); Grid.SetRow(lbl, 1);
            g.Children.Add(lbl);
        }
        return g;
    }

    public static UIElement KeyValue(string key, string value, bool bold = false)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = key, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)) });
        var v = new TextBlock { Text = value, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        Grid.SetColumn(v, 1);
        g.Children.Add(v);
        return g;
    }

    public static UIElement GradeBadge(string letter, Color color) => new Border
    {
        Width = 28, Height = 28, CornerRadius = new CornerRadius(8),
        Background = new SolidColorBrush(color),
        Child = new TextBlock
        {
            Text = letter, Foreground = new SolidColorBrush(Colors.White), FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        },
    };

    public static IReadOnlyList<string> MonthInitials() =>
        Enumerable.Range(1, 12).Select(m => Models.Fmt.MonthShort(m)[..1]).ToList();


    // ---------- v1.1 building blocks ----------
    public static SolidColorBrush Brush(Color c) => new(c);
    public static Color Hex(byte r, byte g, byte b, byte a = 255) => Color.FromArgb(a, r, g, b);

    public static UIElement Chip(string text, Color bg, Color fg, string? icon = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (icon is not null) row.Children.Add(new LucideIcon(icon, 13, new SolidColorBrush(fg)) { VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = text, FontSize = 12, Foreground = new SolidColorBrush(fg), VerticalAlignment = VerticalAlignment.Center });
        return new Border { Background = new SolidColorBrush(bg), CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 4, 11, 5), Child = row };
    }

    public static UIElement Chip(string text, string? icon = null) => Chip(text, Hex(255, 255, 255, 190), Hex(50, 62, 54), icon);

    /// <summary>Headline metric tile in the Kaggle "category tile" style: light fill, outline, icon top-right.</summary>
    public static Border KpiTile(string title, string value, string sub, Color accent, string icon = "activity")
    {
        var muted = Brush(Hex(95, 99, 104));
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = muted, VerticalAlignment = VerticalAlignment.Center });
        var ic = new LucideIcon(icon, 22, Brush(Hex(32, 33, 36)), 1.6) { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(ic, 1); head.Children.Add(ic);

        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(head);
        stack.Children.Add(new TextBlock { Text = value, FontSize = 26, FontWeight = new Windows.UI.Text.FontWeight { Weight = 500 }, TextTrimming = TextTrimming.CharacterEllipsis });
        stack.Children.Add(new TextBlock { Text = sub, FontSize = 13, Foreground = muted, TextTrimming = TextTrimming.CharacterEllipsis });
        return new Border
        {
            Background = Brush(Hex(247, 247, 247)), CornerRadius = new CornerRadius(18), Padding = new Thickness(20, 16, 20, 16),
            BorderBrush = Brush(Hex(227, 227, 227)), BorderThickness = new Thickness(1), Child = stack,
        };
    }

    /// <summary>Horizontal value bar: filled share of a track.</summary>
    public static FrameworkElement HBar(double value01, Color color, double height = 8)
    {
        value01 = Math.Clamp(double.IsNaN(value01) ? 0 : value01, 0, 1);
        var g = new Grid { Height = height };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(value01, 0.0001), GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1 - value01, 0.0001), GridUnitType.Star) });
        var track = new Border { Background = new SolidColorBrush(Hex(0, 0, 0, 22)), CornerRadius = new CornerRadius(height / 2) };
        Grid.SetColumnSpan(track, 2);
        g.Children.Add(track);
        g.Children.Add(new Border { Background = new SolidColorBrush(color), CornerRadius = new CornerRadius(height / 2) });
        return g;
    }

    /// <summary>Label, bar and value on one row.</summary>
    public static UIElement BarRow(string label, double value01, Color color, string valueText, double labelWidth = 110)
    {
        var g = new Grid { ColumnSpacing = 10 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var bar = HBar(value01, color);
        bar.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(bar, 1); g.Children.Add(bar);
        var v = new TextBlock { Text = valueText, FontSize = 12, FontWeight = FontWeights.SemiBold, MinWidth = 52, TextAlignment = TextAlignment.Right };
        Grid.SetColumn(v, 2); g.Children.Add(v);
        return g;
    }

    /// <summary>Stacked proportional bar, e.g. grade coverage.</summary>
    public static UIElement StackedBar(IReadOnlyList<(double Share, Color Color)> parts, double height = 14)
    {
        var g = new Grid { Height = height, ColumnSpacing = 2 };
        int i = 0;
        foreach (var (share, color) in parts)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(share, 0.0001), GridUnitType.Star) });
            var b = new Border { Background = new SolidColorBrush(color), CornerRadius = new CornerRadius(3) };
            Grid.SetColumn(b, i++);
            g.Children.Add(b);
        }
        return g;
    }

    public static Color LevelColor(AdvisoryLevel l) => l switch
    {
        AdvisoryLevel.Good => Hex(46, 125, 50),
        AdvisoryLevel.Info => Hex(2, 119, 189),
        AdvisoryLevel.Caution => Hex(239, 108, 0),
        _ => Hex(198, 40, 40),
    };

    public static UIElement AdvisoryRow(Advisory a, bool compact = false)
    {
        var c = LevelColor(a.Level);
        var text = new StackPanel { Spacing = 1 };
        text.Children.Add(new TextBlock { Text = a.Title, FontWeight = FontWeights.SemiBold, FontSize = 13 });
        text.Children.Add(new TextBlock { Text = a.Detail, FontSize = 12, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)), TextWrapping = TextWrapping.Wrap, MaxLines = compact ? 2 : 0, TextTrimming = TextTrimming.CharacterEllipsis });
        var g = new Grid { ColumnSpacing = 10 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.Children.Add(new Border { Background = new SolidColorBrush(c), CornerRadius = new CornerRadius(2) });
        var icon = new LucideIcon(LucideForEmoji(a.Icon), 20, new SolidColorBrush(c)) { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(icon, 1); g.Children.Add(icon);
        Grid.SetColumn(text, 2); g.Children.Add(text);
        return g;
    }

    /// <summary>Small metric tile (icon, caption, value, hint) for dense weather grids.</summary>
    public static Border MetricTile(string icon, string caption, string value, string hint = "")
    {
        var s = new StackPanel { Spacing = 1 };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        top.Children.Add(new LucideIcon(icon, 15, new SolidColorBrush(Hex(46, 110, 58))) { VerticalAlignment = VerticalAlignment.Center });
        top.Children.Add(new TextBlock { Text = caption, FontSize = 12, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)) });
        s.Children.Add(top);
        s.Children.Add(new TextBlock { Text = value, FontSize = 20, FontWeight = FontWeights.SemiBold });
        s.Children.Add(new TextBlock { Text = hint, FontSize = 11, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)), TextTrimming = TextTrimming.CharacterEllipsis });
        return new Border { Background = new SolidColorBrush(Hex(244, 246, 244)), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 9, 12, 9), Child = s };
    }

    public static TextBlock Caption(string text) => new() { Text = text, FontSize = 12, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)), TextWrapping = TextWrapping.Wrap };
    public static TextBlock SectionTitle(string text) => new() { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)), CharacterSpacing = 40 };

    // ---------- icons & states ----------
    /// <summary>Maps the emoji used by the advisory rules to Lucide icon names.</summary>
    public static string LucideForEmoji(string emoji)
    {
        string e = (emoji ?? "").Replace("\uFE0F", "");
        return e switch
        {
            "💧" => "droplets", "🌡" => "thermometer-sun", "💨" => "wind", "🌧" => "cloud-rain", "⚖" => "scale",
            "🍄" => "bug", "😎" => "sun", "🚜" => "tractor", "🧪" => "flask-conical", "🌱" => "sprout",
            _ => "lightbulb",
        };
    }

    /// <summary>Icon + text on one line (for buttons and chips).</summary>
    public static StackPanel IconLabel(string icon, string text, double iconSize = 16, double spacing = 8)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        s.Children.Add(new LucideIcon(icon, iconSize) { VerticalAlignment = VerticalAlignment.Center });
        s.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return s;
    }

    /// <summary>Placeholder shown inside a card while its data is loading or unavailable.</summary>
    public static UIElement EmptyState(string icon, string title, string detail = "", bool loading = false)
    {
        var s = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0, 14, 0, 14) };
        if (loading) s.Children.Add(new ProgressRing { Width = 26, Height = 26, IsActive = true, HorizontalAlignment = HorizontalAlignment.Center });
        else s.Children.Add(new LucideIcon(icon, 28, new SolidColorBrush(Hex(120, 134, 124))) { HorizontalAlignment = HorizontalAlignment.Center });
        s.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center });
        if (!string.IsNullOrEmpty(detail))
            s.Children.Add(new TextBlock { Text = detail, FontSize = 12, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 95, 99, 104)), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 260, HorizontalAlignment = HorizontalAlignment.Center });
        return s;
    }
}
