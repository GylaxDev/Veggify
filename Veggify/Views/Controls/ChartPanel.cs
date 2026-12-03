using Microsoft.UI.Xaml;
using Veggify.Services;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace Veggify.Views.Controls;

public enum SeriesKind { Bars, Line, Area, Band }

public sealed class ChartSeries
{
    public string Name { get; set; } = "";
    public SeriesKind Kind { get; set; }
    /// <summary>Bars/areas start the axis at zero; set false to zoom on the data range (e.g. a temperature curve).</summary>
    public bool ZeroBased { get; set; } = true;
    public double[] Values { get; set; } = Array.Empty<double>();
    /// <summary>Lower edge for <see cref="SeriesKind.Band"/> (Values is the upper edge).</summary>
    public double[]? Lower { get; set; }
    public Color Color { get; set; } = Color.FromArgb(255, 38, 139, 210);
    public bool Secondary { get; set; }
    public bool Dashed { get; set; }
    public string Unit { get; set; } = "";
    public string Format { get; set; } = "0.#";
    /// <summary>Optional per-bar colour (e.g. suitability score).</summary>
    public Func<int, Color>? ColorOf { get; set; }
}

/// <summary>
/// Small self-drawing chart (bars, lines, areas, bands, optional secondary axis, hover tooltip).
/// Draws with XAML shapes on a Canvas and redraws when resized.
/// </summary>
public sealed class ChartPanel : Grid
{
    private readonly Canvas _canvas = new() { IsHitTestVisible = false };
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Border _tip = new()
    {
        Background = new SolidColorBrush(Color.FromArgb(235, 30, 30, 30)), CornerRadius = new CornerRadius(6),
        Padding = new Thickness(8, 5, 8, 5), Visibility = Visibility.Collapsed,
    };
    private readonly TextBlock _tipText = new() { FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)) };
    private readonly Line _cursor = new()
    {
        Stroke = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), StrokeThickness = 1, Visibility = Visibility.Collapsed,
    };

    private double _left, _right, _top = 20, _bottom = 20, _plotW, _plotH;

    public ChartPanel(double height = 160)
    {
        Height = height;
        Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)); // hit-testable for hover
        _tip.Child = _tipText;
        Children.Add(_canvas);
        Children.Add(_overlay);
        _overlay.Children.Add(_cursor);
        _overlay.Children.Add(_tip);
        SizeChanged += (_, _) => Render();
        PointerMoved += OnPointerMoved;
        PointerExited += (_, _) => { _tip.Visibility = Visibility.Collapsed; _cursor.Visibility = Visibility.Collapsed; };
    }

    public List<ChartSeries> Series { get; } = new();
    public IReadOnlyList<string> AxisLabels { get; set; } = Array.Empty<string>();
    /// <summary>Longer labels for the tooltip (falls back to <see cref="AxisLabels"/>).</summary>
    public IReadOnlyList<string>? TipLabels { get; set; }
    public int LabelEvery { get; set; } = 1;
    public int Highlight { get; set; } = -1;
    public double? YMin { get; set; }
    public double? YMax { get; set; }
    public double? Y2Min { get; set; }
    public double? Y2Max { get; set; }
    public string YUnit { get; set; } = "";
    public string Y2Unit { get; set; } = "";

    private int Count => Series.Count == 0 ? 0 : Series.Max(s => s.Values.Length);

    // ---------- scaling ----------
    private static (double Min, double Max, double Step) Nice(double min, double max, double? fixedMin, double? fixedMax)
    {
        if (double.IsInfinity(min) || double.IsNaN(min)) { min = 0; max = 1; }
        if (fixedMin is { } fm) min = fm;
        if (fixedMax is { } fx) max = fx; else max *= 1.06;
        if (max - min < 1e-9) max = min + 1;
        double raw = (max - min) / 4;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double f = raw / mag;
        double step = mag * (f < 1.5 ? 1 : f < 3 ? 2 : f < 7 ? 5 : 10);
        double lo = fixedMin ?? Math.Floor(min / step) * step;
        double hi = fixedMax ?? Math.Ceiling(max / step) * step;
        return (lo, hi, step);
    }

    private (double Min, double Max, double Step) AxisFor(bool secondary)
    {
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        bool zeroBased = false;
        foreach (var s in Series.Where(s => s.Secondary == secondary))
        {
            foreach (double v in s.Values.Where(v => !double.IsNaN(v))) { min = Math.Min(min, v); max = Math.Max(max, v); }
            if (s.Lower is not null) foreach (double v in s.Lower.Where(v => !double.IsNaN(v))) min = Math.Min(min, v);
            if (s.Kind is SeriesKind.Bars or SeriesKind.Area && s.ZeroBased) zeroBased = true;
        }
        if (double.IsInfinity(min)) return (0, 1, 0.25);
        if (zeroBased) min = Math.Min(min, 0);
        else { double pad = Math.Max((max - min) * 0.1, 0.5); min -= pad; max += pad; }
        return secondary ? Nice(min, max, Y2Min, Y2Max) : Nice(min, max, YMin, YMax);
    }

    /// <summary>Vertical gradient of one colour: opaque-ish at the data edge, fading toward the baseline.</summary>
    private static LinearGradientBrush Fade(Color c, byte top, byte bottom)
    {
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        g.GradientStops.Add(new GradientStop { Color = Color.FromArgb(top, c.R, c.G, c.B), Offset = 0 });
        g.GradientStops.Add(new GradientStop { Color = Color.FromArgb(bottom, c.R, c.G, c.B), Offset = 1 });
        return g;
    }

    // ---------- drawing ----------
    /// <summary>True when the chart sits on an always-dark surface (weather card): light labels and grid.</summary>
    public bool OnDark { get; set; }

    public void Render()
    {
        var prev = Theme.Force;
        if (OnDark) Theme.Force = true;
        try { RenderCore(); } finally { Theme.Force = prev; }
    }

    private void RenderCore()
    {
        _canvas.Children.Clear();
        double w = ActualWidth, h = ActualHeight;
        int n = Count;
        if (w < 60 || h < 50 || n == 0) return;

        bool hasSecondary = Series.Any(s => s.Secondary);
        var a1 = AxisFor(false);
        var a2 = hasSecondary ? AxisFor(true) : (0, 1, 1);
        _left = 40; _right = hasSecondary ? 40 : 8;
        _plotW = w - _left - _right; _plotH = h - _top - _bottom;
        if (_plotW < 20 || _plotH < 20) return;

        double Y1(double v) => _top + _plotH * (1 - (v - a1.Min) / (a1.Max - a1.Min));
        double Y2(double v) => _top + _plotH * (1 - (v - a2.Item1) / (a2.Item2 - a2.Item1));
        double slot = _plotW / n;
        double X(int i) => _left + (i + 0.5) * slot;

        // grid + y labels
        for (double t = a1.Min; t <= a1.Max + a1.Step * 0.01; t += a1.Step)
        {
            double y = Y1(t);
            _canvas.Children.Add(new Line { X1 = _left, X2 = _left + _plotW, Y1 = y, Y2 = y, Stroke = new SolidColorBrush(Theme.Grid), StrokeThickness = 1 });
            AddText(AxisText(t, a1.Step), 2, y - 7, 10, 0.6);
        }
        if (hasSecondary)
            for (double t = a2.Item1; t <= a2.Item2 + a2.Item3 * 0.01; t += a2.Item3)
                AddText(AxisText(t, a2.Item3), _left + _plotW + 4, Y2(t) - 7, 10, 0.6);
        if (!string.IsNullOrEmpty(YUnit)) AddText(YUnit, 2, -2, 9, 0.5);
        if (hasSecondary && !string.IsNullOrEmpty(Y2Unit)) AddText(Y2Unit, _left + _plotW + 4, -2, 9, 0.5);

        // highlight
        if (Highlight >= 0 && Highlight < n)
        {
            var hl = new Rectangle { Width = slot, Height = _plotH, Fill = new SolidColorBrush(Color.FromArgb(26, 249, 168, 37)) };
            Canvas.SetLeft(hl, _left + Highlight * slot); Canvas.SetTop(hl, _top);
            _canvas.Children.Add(hl);
        }

        // x labels
        for (int i = 0; i < n && i < AxisLabels.Count; i += Math.Max(1, LabelEvery))
            AddText(AxisLabels[i], X(i) - 10, _top + _plotH + 3, 10, 0.65);

        // series (bands/areas first, then bars, then lines)
        int barSeries = Series.Count(s => s.Kind == SeriesKind.Bars), barIdx = 0;
        foreach (var s in Series.Where(s => s.Kind is SeriesKind.Band or SeriesKind.Area))
        {
            double Yf(double v) => s.Secondary ? Y2(v) : Y1(v);
            var pts = new PointCollection();
            double baseline = s.Secondary ? Y2(Math.Max(a2.Item1, 0)) : Y1(Math.Max(a1.Min, 0));
            var up = new List<Point>(); var lo = new List<Point>();
            for (int i = 0; i < s.Values.Length; i++)
            {
                if (double.IsNaN(s.Values[i])) continue;
                up.Add(new Point(X(i), Yf(s.Values[i])));
                lo.Add(new Point(X(i), s.Kind == SeriesKind.Band && s.Lower is not null ? Yf(s.Lower[i]) : baseline));
            }
            if (up.Count < 2) continue;
            foreach (var p in up) pts.Add(p);
            for (int i = lo.Count - 1; i >= 0; i--) pts.Add(lo[i]);
            _canvas.Children.Add(new Polygon { Points = pts, Fill = Fade(s.Color, s.Kind == SeriesKind.Area ? (byte)120 : (byte)85, s.Kind == SeriesKind.Area ? (byte)0 : (byte)35) });
            if (s.Kind == SeriesKind.Area) AddLine(s, up);
        }
        foreach (var s in Series.Where(s => s.Kind == SeriesKind.Bars))
        {
            double Yf(double v) => s.Secondary ? Y2(v) : Y1(v);
            double bw = slot * 0.7 / Math.Max(barSeries, 1);
            for (int i = 0; i < s.Values.Length; i++)
            {
                if (double.IsNaN(s.Values[i])) continue;
                double top = Yf(s.Values[i]), bottom = Yf(Math.Max(0, s.Secondary ? a2.Item1 : a1.Min));
                var c = s.ColorOf?.Invoke(i) ?? s.Color;
                var bar = new Rectangle
                {
                    Width = Math.Max(1, bw - 1), Height = Math.Max(1.5, Math.Abs(bottom - top)),
                    RadiusX = 2.5, RadiusY = 2.5, Fill = Fade(c, 255, 140),
                };
                Canvas.SetLeft(bar, X(i) - slot * 0.35 + barIdx * bw);
                Canvas.SetTop(bar, Math.Min(top, bottom));
                _canvas.Children.Add(bar);
            }
            barIdx++;
        }
        foreach (var s in Series.Where(s => s.Kind == SeriesKind.Line))
        {
            double Yf(double v) => s.Secondary ? Y2(v) : Y1(v);
            var pts = new List<Point>();
            for (int i = 0; i < s.Values.Length; i++) if (!double.IsNaN(s.Values[i])) pts.Add(new Point(X(i), Yf(s.Values[i])));
            AddLine(s, pts);
            if (n <= 14) foreach (var p in pts)
            {
                var dot = new Ellipse { Width = 5, Height = 5, Fill = new SolidColorBrush(s.Color) };
                Canvas.SetLeft(dot, p.X - 2.5); Canvas.SetTop(dot, p.Y - 2.5);
                _canvas.Children.Add(dot);
            }
        }
    }

    private void AddLine(ChartSeries s, List<Point> pts)
    {
        if (pts.Count < 2) return;
        var pl = new Polyline { Stroke = new SolidColorBrush(s.Color), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
        if (s.Dashed) pl.StrokeDashArray = new DoubleCollection { 4, 3 };
        foreach (var p in pts) pl.Points.Add(p);
        _canvas.Children.Add(pl);
    }

    private void AddText(string text, double x, double y, double size, double opacity)
    {
        var tb = new TextBlock { Text = text, FontSize = size, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb((byte)(255 * (Theme.Force == true ? 0.9 : Math.Clamp(opacity, 0.45, 1.0))), Theme.ChartText.R, Theme.ChartText.G, Theme.ChartText.B)) };
        Canvas.SetLeft(tb, x); Canvas.SetTop(tb, y);
        _canvas.Children.Add(tb);
    }

    private static string AxisText(double v, double step) =>
        step >= 1 ? v.ToString("0") : step >= 0.1 ? v.ToString("0.0") : v.ToString("0.00");

    // ---------- hover ----------
    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        int n = Count;
        if (n == 0 || _plotW <= 0) return;
        var p = e.GetCurrentPoint(this).Position;
        int i = (int)Math.Floor((p.X - _left) / (_plotW / n));
        if (i < 0 || i >= n || p.Y < _top || p.Y > _top + _plotH) { _tip.Visibility = Visibility.Collapsed; _cursor.Visibility = Visibility.Collapsed; return; }

        var labels = TipLabels ?? AxisLabels;
        var lines = new List<string>();
        if (i < labels.Count) lines.Add(labels[i]);
        foreach (var s in Series)
            if (i < s.Values.Length && !double.IsNaN(s.Values[i]))
            {
                string name = string.IsNullOrEmpty(s.Name) ? "" : s.Name + ": ";
                string val = s.Values[i].ToString(s.Format, System.Globalization.CultureInfo.InvariantCulture) + s.Unit;
                if (s.Kind == SeriesKind.Band && s.Lower is not null)
                    val = s.Lower[i].ToString(s.Format, System.Globalization.CultureInfo.InvariantCulture) + " – " + val;
                lines.Add(name + val);
            }
        _tipText.Text = string.Join("\n", lines);

        double cx = _left + (i + 0.5) * (_plotW / n);
        _cursor.X1 = _cursor.X2 = cx; _cursor.Y1 = _top; _cursor.Y2 = _top + _plotH;
        _cursor.Visibility = Visibility.Visible;
        _tip.Visibility = Visibility.Visible;
        _tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double tx = cx + 10;
        if (tx + _tip.DesiredSize.Width > ActualWidth) tx = cx - 10 - _tip.DesiredSize.Width;
        Canvas.SetLeft(_tip, Math.Max(0, tx));
        Canvas.SetTop(_tip, _top + 2);
    }
}
