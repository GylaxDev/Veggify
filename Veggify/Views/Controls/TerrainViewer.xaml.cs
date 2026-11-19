using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Veggify.Models;
using Veggify.Rendering;
using Veggify.ViewModels;
using Windows.Foundation;
using Windows.UI;

namespace Veggify.Views.Controls;

/// <summary>
/// 3-D surface / top-down topographic map of a chunked terrain. Rendering is done by the software
/// <see cref="TerrainRenderer"/> into a WriteableBitmap (z-buffered, so thousands of cells stay responsive);
/// labels and the location pin are lightweight XAML overlays.
/// </summary>
public sealed partial class TerrainViewer : UserControl
{
    private readonly TerrainRenderer _renderer = new();
    private readonly ViewState _view = new();
    private readonly RenderOptions _opt = new();
    private WriteableBitmap? _bmp;
    private PixelFrame? _frame;
    private RenderStats? _stats;
    private bool _dragging, _panning;
    private Point _last;

    public TerrainViewer()
    {
        InitializeComponent();
        _renderer.SetExaggeration(3);
    }

    /// <summary>Raised in map mode while hovering (null when outside the map or in 3-D mode).</summary>
    public event EventHandler<PickInfo?>? Hover;
    /// <summary>Raised after every full-quality render (contour interval, counts).</summary>
    public event EventHandler? Rendered;

    public RenderStats? Stats => _stats;
    public ViewMode Mode => _view.Mode;
    public TerrainGrid? Terrain => _renderer.Terrain;

    // ---------- configuration ----------
    public void SetTerrain(TerrainGrid? t)
    {
        _renderer.SetTerrain(t);
        EmptyPanel.Visibility = t is null ? Visibility.Visible : Visibility.Collapsed;
        Redraw();
    }
    public void SetExaggeration(double e) { _renderer.SetExaggeration(e); Redraw(); }
    public void SetColorizer(Func<int, int, Color>? f)
    {
        _renderer.SetColorizer(f is null ? null : (r, c) => Palette.ToPx(f(r, c)));
        Redraw();
    }
    public void SetMode(ViewMode mode) { _view.SetMode(mode); Redraw(); }
    public void SetContours(bool show, double intervalM) { _opt.ShowContours = show; _opt.ContourInterval = intervalM; Redraw(); }
    public void SetChunkBorders(bool show) { _opt.ShowChunkBorders = show; Redraw(); }
    public void SetLabels(bool show) { _opt.ShowLabels = show; Redraw(); }
    public void ResetView() { _view.Reset(); Redraw(); }

    // ---------- toolbar ----------
    private void ZoomBy(double factor)
    {
        double newZoom = Math.Clamp(_view.Zoom * factor, 0.4, 12);
        double f = newZoom / _view.Zoom;
        _view.PanX *= f; _view.PanY *= f;      // zoom about the centre of the view
        _view.Zoom = newZoom;
        Redraw();
    }
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ZoomBy(1.3);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ZoomBy(1 / 1.3);
    private void Reset_Click(object sender, RoutedEventArgs e) => ResetView();
    private void Compass_Click(object sender, RoutedEventArgs e) => ResetView();

    // ---------- drawing ----------
    private void Surface_SizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

    private void Redraw()
    {
        double w = Surface.ActualWidth, h = Surface.ActualHeight;
        if (w < 40 || h < 40) return;

        double dpi = XamlRoot?.RasterizationScale ?? 1.0;
        double quality = _dragging ? 0.6 : 1.0;
        int fw = (int)Math.Clamp(w * dpi * quality, 64, 1800), fh = (int)Math.Clamp(h * dpi * quality, 64, 1400);
        if (_frame is null || _frame.Width != fw || _frame.Height != fh)
        {
            _frame = new PixelFrame(fw, fh);
            _bmp = new WriteableBitmap(fw, fh);
            View.Source = _bmp;
        }

        int n = _renderer.Terrain?.Size ?? 0;
        _opt.Lod = _dragging && n > 72 ? 2 : 1;
        _opt.CollectLabels = !_dragging;
        _stats = _renderer.Render(_frame, _view, _opt);
        _frame.RoundCorners((int)(18 * dpi * quality));
        CompassRotate.Angle = _renderer.NorthAngleDeg - 45;   // the navigation icon points up-right by default

        using (var s = _bmp!.PixelBuffer.AsStream())
            s.Write(MemoryMarshal.AsBytes(_frame.Px.AsSpan()));
        _bmp.Invalidate();

        RebuildOverlay(w);
        if (!_dragging) Rendered?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildOverlay(double w)
    {
        Overlay.Children.Clear();
        if (_frame is null || _stats is null || _renderer.Terrain is not { } t) return;
        double k = w / _frame.Width;   // frame pixels → DIPs

        if (!_dragging)
            foreach (var l in _stats.Labels)
            {
                var tb = new TextBlock { Text = l.Text + " m", FontSize = 10, FontWeight = new Windows.UI.Text.FontWeight { Weight = 500 }, Foreground = new SolidColorBrush(Color.FromArgb(255, 52, 32, 16)) };
                var chip = new Border
                {
                    Child = tb, Background = new SolidColorBrush(Color.FromArgb(214, 255, 255, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(28, 0, 0, 0)), BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8), Padding = new Thickness(5, 1, 5, 1),
                };
                Canvas.SetLeft(chip, l.X * k - 16); Canvas.SetTop(chip, l.Y * k - 9);
                Overlay.Children.Add(chip);
            }

        // location pin: soft halo + white-ringed dot
        var (col, row) = t.GridOf(t.Center);
        if (col >= 0 && row >= 0 && col <= t.Size - 1 && row <= t.Size - 1)
        {
            var (px, py) = _renderer.ProjectGrid(col, row);
            var halo = new Ellipse { Width = 34, Height = 34, Fill = new SolidColorBrush(Color.FromArgb(56, 211, 47, 47)) };
            var pin = new Ellipse
            {
                Width = 16, Height = 16, Fill = new SolidColorBrush(Color.FromArgb(255, 211, 47, 47)),
                Stroke = new SolidColorBrush(Colors.White), StrokeThickness = 3,
            };
            Canvas.SetLeft(halo, px * k - 17); Canvas.SetTop(halo, py * k - 17);
            Canvas.SetLeft(pin, px * k - 8); Canvas.SetTop(pin, py * k - 8);
            Overlay.Children.Add(halo); Overlay.Children.Add(pin);
        }

        if (_view.Mode == ViewMode.TopoMap) AddScaleBar(k);
    }

    /// <summary>Scale bar for the top-down map (3-D perspective has no single scale).</summary>
    private void AddScaleBar(double k)
    {
        double mpp = _renderer.MetersPerFramePixel;
        if (mpp <= 0) return;
        double dipsPerMeter = k / mpp;
        double[] nice = { 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000 };
        double meters = nice[0];
        foreach (var m in nice) { meters = m; if (m * dipsPerMeter >= 80) break; }
        double len = meters * dipsPerMeter;
        string label = meters >= 1000 ? $"{meters / 1000:0.#} km" : $"{meters:0} m";

        var bar = new Border { Width = len, Height = 7, BorderBrush = new SolidColorBrush(Color.FromArgb(255, 32, 33, 36)), BorderThickness = new Thickness(2, 0, 2, 2) };
        var panel = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = new Windows.UI.Text.FontWeight { Weight = 500 }, HorizontalAlignment = HorizontalAlignment.Center, Foreground = new SolidColorBrush(Color.FromArgb(255, 32, 33, 36)) });
        panel.Children.Add(bar);
        var chip = new Border
        {
            Child = panel, Background = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(28, 0, 0, 0)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 6, 12, 7),
        };
        double cw = len + 24 + 4;
        Canvas.SetLeft(chip, Surface.ActualWidth / 2 - cw / 2);
        Canvas.SetTop(chip, Surface.ActualHeight - 62);
        Overlay.Children.Add(chip);
    }

    // ---------- interaction ----------
    private void Surface_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(Surface);
        _last = pt.Position;
        _panning = pt.Properties.IsRightButtonPressed || pt.Properties.IsMiddleButtonPressed || _view.Mode == ViewMode.TopoMap;
        _dragging = true;
        Surface.CapturePointer(e.Pointer);
    }

    private void Surface_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var pos = e.GetCurrentPoint(Surface).Position;
        if (!_dragging)
        {
            if (_view.Mode == ViewMode.TopoMap && _frame is not null)
            {
                double fx = _frame.Width / Surface.ActualWidth, fy = _frame.Height / Surface.ActualHeight;
                Hover?.Invoke(this, _renderer.Pick(_view, pos.X * fx, pos.Y * fy, _frame.Width, _frame.Height));
            }
            return;
        }
        double dx = pos.X - _last.X, dy = pos.Y - _last.Y;
        _last = pos;
        if (_panning)
        {
            _view.PanX += dx / Surface.ActualWidth;
            _view.PanY += dy / Surface.ActualHeight;
        }
        else
        {
            _view.Yaw += dx * 0.01;
            _view.Pitch = Math.Clamp(_view.Pitch + dy * 0.01, 0.15, 1.5);
        }
        Redraw();
    }

    private void Surface_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        Surface.ReleasePointerCaptures();
        Redraw(); // full-quality frame + labels
    }

    private void Surface_PointerExited(object sender, PointerRoutedEventArgs e) => Hover?.Invoke(this, null);

    private void Surface_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(Surface);
        double factor = pt.Properties.MouseWheelDelta > 0 ? 1.15 : 1 / 1.15;
        double newZoom = Math.Clamp(_view.Zoom * factor, 0.4, 12);
        factor = newZoom / _view.Zoom;
        // keep the point under the cursor fixed
        double w = Surface.ActualWidth, h = Surface.ActualHeight;
        double cx = w / 2 + _view.PanX * w, cy = h / 2 + _view.PanY * h;
        double ncx = pt.Position.X - (pt.Position.X - cx) * factor, ncy = pt.Position.Y - (pt.Position.Y - cy) * factor;
        _view.PanX = (ncx - w / 2) / w; _view.PanY = (ncy - h / 2) / h;
        _view.Zoom = newZoom;
        Redraw();
        e.Handled = true;
    }

    private void Surface_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) => ResetView();
}
