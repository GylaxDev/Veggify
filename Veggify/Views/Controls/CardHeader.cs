using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Veggify.Views.Controls;

/// <summary>Card heading: a tinted rounded icon badge followed by the title.
/// XAML: &lt;ctl:CardHeader Icon="chart-spline" Title="Data Trends" Accent="#268BD2" /&gt;</summary>
public sealed class CardHeader : UserControl
{
    public CardHeader() { Rebuild(); }

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(string), typeof(CardHeader), new PropertyMetadata("circle-alert", (d, _) => ((CardHeader)d).Rebuild()));
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(CardHeader), new PropertyMetadata("", (d, _) => ((CardHeader)d).Rebuild()));
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Color), typeof(CardHeader), new PropertyMetadata(Color.FromArgb(255, 46, 125, 50), (d, _) => ((CardHeader)d).Rebuild()));
    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(
        nameof(Subtitle), typeof(string), typeof(CardHeader), new PropertyMetadata("", (d, _) => ((CardHeader)d).Rebuild()));

    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public Color Accent { get => (Color)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    private void Rebuild()
    {
        var icon = new LucideIcon(Icon, 24, new SolidColorBrush(Color.FromArgb(255, 32, 33, 36)), 1.6) { VerticalAlignment = VerticalAlignment.Center };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = Title, FontSize = 20, FontWeight = new Windows.UI.Text.FontWeight { Weight = 500 }, Foreground = new SolidColorBrush(Color.FromArgb(255, 32, 33, 36)) });
        if (!string.IsNullOrEmpty(Subtitle))
            text.Children.Add(new TextBlock { Text = Subtitle, FontSize = 13, Foreground = new SolidColorBrush(Color.FromArgb(255, 95, 99, 104)) });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        row.Children.Add(icon);
        row.Children.Add(text);
        Content = row;
    }
}
