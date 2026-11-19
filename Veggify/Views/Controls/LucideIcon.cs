using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using XPath = Microsoft.UI.Xaml.Shapes.Path;

namespace Veggify.Views.Controls;

/// <summary>
/// Lucide icon (https://lucide.dev, ISC licence) drawn from vector path data, so no icon font is needed.
/// XAML:  &lt;ctl:LucideIcon Name="house" Size="18" /&gt;   Code:  new LucideIcon("sprout", 20, brush)
/// The stroke follows <see cref="Control.Foreground"/>, so it recolours with the parent like text does.
/// </summary>
public sealed class LucideIcon : UserControl
{
    public LucideIcon()
    {
        IsTabStop = false;
        IsHitTestVisible = false;
        Rebuild();
        Loaded += (_, _) => FollowParentButton();
    }

    public LucideIcon(string name, double size = 20, Microsoft.UI.Xaml.Media.Brush? foreground = null, double strokeWidth = 2) : this()
    {
        _name = name; _size = size; _stroke = strokeWidth;
        if (foreground is not null) Foreground = foreground;
        Rebuild();
    }

    private string _name = "circle-alert";
    private double _size = 20, _stroke = 2;

    public static readonly DependencyProperty IconNameProperty = DependencyProperty.Register(
        nameof(IconName), typeof(string), typeof(LucideIcon), new PropertyMetadata("circle-alert", (d, e) => { ((LucideIcon)d)._name = (string)e.NewValue; ((LucideIcon)d).Rebuild(); }));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(LucideIcon), new PropertyMetadata(20.0, (d, e) => { ((LucideIcon)d)._size = (double)e.NewValue; ((LucideIcon)d).Rebuild(); }));
    public static readonly DependencyProperty StrokeWidthProperty = DependencyProperty.Register(
        nameof(StrokeWidth), typeof(double), typeof(LucideIcon), new PropertyMetadata(2.0, (d, e) => { ((LucideIcon)d)._stroke = (double)e.NewValue; ((LucideIcon)d).Rebuild(); }));

    /// <summary>Lucide icon name, e.g. "house", "cloud-rain". Use as <c>IconName="house"</c> in XAML.</summary>
    public string IconName { get => (string)GetValue(IconNameProperty); set => SetValue(IconNameProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public double StrokeWidth { get => (double)GetValue(StrokeWidthProperty); set => SetValue(StrokeWidthProperty, value); }

    private void Rebuild()
    {
        Width = Height = _size;
        if (!LucideData.Paths.TryGetValue(_name, out var data)) data = LucideData.Paths["circle-alert"];
        // A fresh Geometry per instance: WinUI geometries should not be shared between shapes.
        var geos = data.Select(d => (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), d)).ToArray();

        var canvas = new Canvas { Width = 24, Height = 24 };
        foreach (var g in geos)
        {
            var path = new XPath
            {
                Data = g,
                StrokeThickness = _stroke,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = null,
            };
            // Bound (not copied) so the stroke follows Foreground, including values inherited from a Button or theme.
            path.SetBinding(XPath.StrokeProperty, new Binding { Source = this, Path = new PropertyPath(nameof(Foreground)) });
            canvas.Children.Add(path);
        }
        Content = new Viewbox { Width = _size, Height = _size, Stretch = Stretch.Uniform, Child = canvas };
    }

    /// <summary>
    /// A UserControl does not inherit Foreground through a Button's template, so an icon inside a button would stay
    /// dark on an accent (white-text) button. If no colour was set explicitly, follow the enclosing Button.
    /// </summary>
    private void FollowParentButton()
    {
        if (ReadLocalValue(ForegroundProperty) != DependencyProperty.UnsetValue) return;
        for (DependencyObject? d = VisualTreeHelper.GetParent(this); d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is Button b)
            {
                SetBinding(ForegroundProperty, new Binding { Source = b, Path = new PropertyPath(nameof(Foreground)) });
                return;
            }
    }
}
