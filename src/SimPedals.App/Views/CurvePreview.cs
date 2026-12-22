using System.Windows;
using System.Windows.Media;

namespace SimPedals.App.Views;

/// <summary>
/// Zeichnet eine Kennlinie (Eingang X, Ausgang Y, 0..1) mit Raster und optionalem Live-Punkt.
/// Farben kommen aus den Theme-Ressourcen und passen sich beim Themewechsel an.
/// </summary>
public sealed class CurvePreview : FrameworkElement
{
    public static readonly DependencyProperty CurveProperty = DependencyProperty.Register(
        nameof(Curve), typeof(IReadOnlyList<(double X, double Y)>), typeof(CurvePreview),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MarkerXProperty = DependencyProperty.Register(
        nameof(MarkerX), typeof(double), typeof(CurvePreview),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MarkerYProperty = DependencyProperty.Register(
        nameof(MarkerY), typeof(double), typeof(CurvePreview),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowMarkerProperty = DependencyProperty.Register(
        nameof(ShowMarker), typeof(bool), typeof(CurvePreview),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<(double X, double Y)>? Curve
    {
        get => (IReadOnlyList<(double X, double Y)>?)GetValue(CurveProperty);
        set => SetValue(CurveProperty, value);
    }

    public double MarkerX { get => (double)GetValue(MarkerXProperty); set => SetValue(MarkerXProperty, value); }
    public double MarkerY { get => (double)GetValue(MarkerYProperty); set => SetValue(MarkerYProperty, value); }
    public bool ShowMarker { get => (bool)GetValue(ShowMarkerProperty); set => SetValue(ShowMarkerProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 20 || h < 20) return;

        const double pad = 8;
        var area = new Rect(pad, pad, w - 2 * pad, h - 2 * pad);

        var grid = new Pen(Brush("Border", Brushes.Gray), 1);
        var line = new Pen(Brush("Accent", Brushes.DodgerBlue), 2.5) { LineJoin = PenLineJoin.Round };

        dc.DrawRectangle(Brush("SurfaceAlt", Brushes.Black), grid, area);
        for (var i = 1; i < 4; i++)
        {
            var x = area.Left + area.Width * i / 4;
            var y = area.Top + area.Height * i / 4;
            dc.DrawLine(grid, new Point(x, area.Top), new Point(x, area.Bottom));
            dc.DrawLine(grid, new Point(area.Left, y), new Point(area.Right, y));
        }

        var points = Curve;
        if (points is { Count: > 1 })
        {
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(Map(area, points[0].X, points[0].Y), false, false);
                for (var i = 1; i < points.Count; i++) ctx.LineTo(Map(area, points[i].X, points[i].Y), true, true);
            }
            geometry.Freeze();
            dc.DrawGeometry(null, line, geometry);
        }

        if (ShowMarker)
        {
            var p = Map(area, MarkerX, MarkerY);
            dc.DrawEllipse(Brush("Warn", Brushes.Orange), null, p, 5, 5);
        }
    }

    private static Point Map(Rect area, double x, double y) =>
        new(area.Left + Math.Clamp(x, 0, 1) * area.Width, area.Bottom - Math.Clamp(y, 0, 1) * area.Height);

    private Brush Brush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;
}
