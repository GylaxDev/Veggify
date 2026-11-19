using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Veggify.Views.Controls;

/// <summary>One line of a settings card: title + explanation on the left, the control on the right.
/// XAML: &lt;ctl:SettingRow Title="…" Description="…"&gt;&lt;ToggleSwitch /&gt;&lt;/ctl:SettingRow&gt;</summary>
[ContentProperty(Name = nameof(Control))]
public sealed class SettingRow : UserControl
{
    public SettingRow() { HorizontalContentAlignment = HorizontalAlignment.Stretch; Rebuild(); }

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingRow), new PropertyMetadata("", (d, _) => ((SettingRow)d).Rebuild()));
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingRow), new PropertyMetadata("", (d, _) => ((SettingRow)d).Rebuild()));
    public static readonly DependencyProperty ControlProperty = DependencyProperty.Register(nameof(Control), typeof(UIElement), typeof(SettingRow), new PropertyMetadata(null, (d, _) => ((SettingRow)d).Rebuild()));

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    public UIElement? Control { get => (UIElement?)GetValue(ControlProperty); set => SetValue(ControlProperty, value); }

    private void Rebuild()
    {
        if (Control?.GetType() is not null && Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(Control) is Panel old) old.Children.Remove(Control);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Margin = new Thickness(0, 0, 24, 0) };
        text.Children.Add(new TextBlock { Text = Title, FontSize = 16 });
        if (!string.IsNullOrEmpty(Description))
            text.Children.Add(new TextBlock { Text = Description, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromArgb(255, 95, 99, 104)) });

        var g = new Grid { Padding = new Thickness(0, 14, 0, 14), BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = new SolidColorBrush(Color.FromArgb(255, 238, 238, 238)) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(text);
        if (Control is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(fe, 1);
            g.Children.Add(fe);
        }
        Content = g;
    }
}
