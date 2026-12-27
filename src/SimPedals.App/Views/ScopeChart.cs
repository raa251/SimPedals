using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SimPedals.App.ViewModels;
using SimPedals.Core.Localization;
using SimPedals.Core.Scope;

namespace SimPedals.App.Views;

/// <summary>
/// Zeichnet je sichtbarem Signal ein eigenes Diagramm untereinander; Zeitachse, Cursor, Messpunkte, Zoom und
/// Ereignislinien sind fuer alle gleich.
/// </summary>
public sealed class ScopeChart : FrameworkElement
{
    public const double AxisWidth = 62;
    private const double HeaderHeight = 18;
    private const double LaneGap = 6;

    private ScopeViewModel? _vm;
    private Point? _dragStart;
    private double _dragLastX;
    private bool _dragging;
    private ScopeColumn[] _columns = Array.Empty<ScopeColumn>();

    public ScopeChart()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
    }

    /// <summary>Umgebender ScrollViewer: nur sichtbare Diagramme werden berechnet.</summary>
    public ScrollViewer? Viewer { get; set; }

    public ScopeViewModel? Model
    {
        get => _vm;
        set
        {
            _vm = value;
            Redraw();
        }
    }

    public void Redraw()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    private double PlotWidth => Math.Max(1, ActualWidth - AxisWidth);

    protected override Size MeasureOverride(Size availableSize)
    {
        var lanes = _vm?.VisibleSignals.Count() ?? 0;
        var width = double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width;
        return new Size(width, Math.Max(40, lanes * ((_vm?.LaneHeight ?? 100) + LaneGap)));
    }

    protected override void OnRender(DrawingContext dc)
    {
        // Durchsichtiger Hintergrund, damit Mausereignisse auch zwischen den Linien ankommen
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_vm == null || ActualWidth < AxisWidth + 40) return;

        var signals = _vm.VisibleSignals.ToList();
        if (signals.Count == 0)
        {
            DrawText(dc, Loc.Instance.T("scope.noSignals"), new Point(8, 8), "TextMuted", 13);
            return;
        }

        var laneHeight = _vm.LaneHeight;
        var top = Viewer?.VerticalOffset ?? 0;
        var bottom = top + (Viewer?.ViewportHeight ?? ActualHeight);
        for (var i = 0; i < signals.Count; i++)
        {
            var y = i * (laneHeight + LaneGap);
            if (y + laneHeight < top || y > bottom) continue;
            DrawLane(dc, signals[i], new Rect(0, y, ActualWidth, laneHeight));
        }

        DrawOverlay(dc, signals.Count * (laneHeight + LaneGap) - LaneGap);
    }

    private void DrawLane(DrawingContext dc, ScopeSignalItem item, Rect lane)
    {
        var vm = _vm!;
        var info = item.Info;
        var data = vm.Data;
        var plot = new Rect(AxisWidth, lane.Top + HeaderHeight, PlotWidth, lane.Height - HeaderHeight);
        var (from, to) = (vm.Viewport.Start, vm.Viewport.End);

        var grid = new Pen(Brush("Border"), 1);
        dc.DrawRectangle(Brush("Surface"), grid, plot);

        var width = Math.Max(1, (int)plot.Width);
        if (_columns.Length != width) _columns = new ScopeColumn[width];
        data.Decimate(info.Signal, from, to, _columns);

        // Wertebereich
        double min = info.Min, max = info.Max;
        if (vm.AutoScale)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var c in _columns)
            {
                if (!c.HasData) continue;
                lo = Math.Min(lo, c.Min);
                hi = Math.Max(hi, c.Max);
            }
            if (lo <= hi)
            {
                // Mindestspanne, damit reines Rauschen nicht wie ein Ausschlag ueber die volle Hoehe aussieht
                var span = Math.Max(hi - lo, info.Decimals == 0 ? 4 : 1);
                var mid = (lo + hi) / 2;
                min = mid - span * 0.55;
                max = mid + span * 0.55;
            }
        }

        var step = ScopeViewport.GridStep(to - from, 8);
        for (var t = Math.Ceiling(from / step) * step; t <= to; t += step)
        {
            var x = X(t);
            dc.DrawLine(grid, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }
        dc.DrawLine(grid, new Point(plot.Left, plot.Top + plot.Height / 2), new Point(plot.Right, plot.Top + plot.Height / 2));

        var format = "F" + info.Decimals;
        DrawRight(dc, max.ToString(format, CultureInfo.CurrentCulture), AxisWidth - 6, plot.Top - 1);
        DrawRight(dc, ((min + max) / 2).ToString(format, CultureInfo.CurrentCulture), AxisWidth - 6, plot.Top + plot.Height / 2 - 7);
        DrawRight(dc, min.ToString(format, CultureInfo.CurrentCulture), AxisWidth - 6, plot.Bottom - 14);

        dc.PushClip(new RectangleGeometry(plot));
        DrawSignal(dc, info, plot, min, max, to - from);
        dc.Pop();

        // Kopfzeile: Name, Wert am Cursor (sonst letzter Wert), Statistik
        var cursor = vm.CursorTime ?? to;
        var index = data.IndexAt(cursor);
        var value = index >= 0 ? data.ValueAt(info.Signal, index) : float.NaN;
        var unit = info.Unit.Length > 0 ? " " + info.Unit : "";
        var title = $"{item.Name}:  {Format(value)}{unit}";
        var titleWidth = DrawText(dc, title, new Point(plot.Left, lane.Top), ColorKey(info), 12.5, bold: true);

        var (a, b, fromPoints) = vm.Range;
        var stats = data.Statistics(info.Signal, a, b);
        if (stats.Count == 0) return;
        var text = $"min {Format(stats.Min)}   max {Format(stats.Max)}   ø {Format(stats.Average)}   SS {Format(stats.PeakToPeak)}   σ {stats.StdDev.ToString("F" + (info.Decimals + 1), CultureInfo.CurrentCulture)}";
        if (fromPoints)
        {
            var ia = data.IndexAt(vm.PointA!.Value);
            var ib = data.IndexAt(vm.PointB!.Value);
            if (ia >= 0 && ib >= 0) text += $"   Δ(B−A) {Format(data.ValueAt(info.Signal, ib) - data.ValueAt(info.Signal, ia))}";
        }
        DrawText(dc, text, new Point(plot.Left + titleWidth + 18, lane.Top + 1), "TextMuted", 11.5);

        string Format(double v) => double.IsNaN(v) ? "–" : v.ToString(format, CultureInfo.CurrentCulture);
    }

    private void DrawSignal(DrawingContext dc, ScopeSignalInfo info, Rect plot, double min, double max, double duration)
    {
        // Spalten ohne Messpunkt entstehen beim Hineinzoomen; erst eine laengere Pause ist eine echte Luecke.
        var gapColumns = Math.Max(3, 0.05 / duration * _columns.Length);
        double Y(float v) => plot.Bottom - (v - min) / (max - min) * plot.Height;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            var previous = -1;
            var previousY = 0.0;
            for (var i = 0; i < _columns.Length; i++)
            {
                var c = _columns[i];
                if (!c.HasData) continue;
                var x = plot.Left + i + 0.5;
                var first = new Point(x, Y(c.First));
                if (previous < 0 || i - previous > gapColumns) ctx.BeginFigure(first, false, false);
                else
                {
                    if (info.Step) ctx.LineTo(new Point(x, previousY), true, false);
                    ctx.LineTo(first, true, false);
                }
                if (c.Max > c.Min)
                {
                    ctx.LineTo(new Point(x, Y(c.Min)), true, false);
                    ctx.LineTo(new Point(x, Y(c.Max)), true, false);
                }
                previousY = Y(c.Last);
                // Kurzer Strich, damit auch einzelne Messpunkte sichtbar sind
                ctx.LineTo(new Point(x + 0.7, previousY), true, false);
                previous = i;
            }
        }
        geometry.Freeze();
        dc.DrawGeometry(null, new Pen(Brush(ColorKey(info)), 1.4) { LineJoin = PenLineJoin.Bevel }, geometry);
    }

    private void DrawOverlay(DrawingContext dc, double height)
    {
        var vm = _vm!;
        var (from, to) = (vm.Viewport.Start, vm.Viewport.End);

        if (vm.Range.FromPoints)
        {
            var (a, b, _) = vm.Range;
            var left = Math.Max(AxisWidth, X(a));
            var right = Math.Min(ActualWidth, X(b));
            if (right > left)
            {
                var shade = Brush("Accent").Clone();
                shade.Opacity = 0.08;
                dc.DrawRectangle(shade, null, new Rect(left, 0, right - left, height));
            }
        }

        foreach (var e in vm.Data.Events)
        {
            if (e.Time < from || e.Time > to) continue;
            var key = e.Kind switch
            {
                ScopeEventKind.Marker => "Accent",
                ScopeEventKind.ConnectionRestored => "Ok",
                ScopeEventKind.ConnectionLost or ScopeEventKind.Hx711NotReady => "Bad",
                _ => "Warn",
            };
            Line(e.Time, new Pen(Brush(key), 1) { DashStyle = DashStyles.Dash });
        }

        if (vm.PointA is { } pa) Point_(pa, "A");
        if (vm.PointB is { } pb) Point_(pb, "B");
        if (vm.CursorTime is { } c && c >= from && c <= to) Line(c, new Pen(Brush("TextMuted"), 1));

        void Line(double time, Pen pen)
        {
            var x = Math.Round(X(time)) + 0.5;
            dc.DrawLine(pen, new Point(x, 0), new Point(x, height));
        }

        void Point_(double time, string label)
        {
            if (time < from || time > to) return;
            Line(time, new Pen(Brush("Text"), 1.2));
            DrawText(dc, label, new Point(X(time) + 3, (Viewer?.VerticalOffset ?? 0) + HeaderHeight), "Text", 12, bold: true);
        }
    }

    private double X(double time) => AxisWidth + (time - _vm!.Viewport.Start) / _vm.Viewport.Duration * PlotWidth;

    private double TimeAt(double x) => _vm!.Viewport.Start + (x - AxisWidth) / PlotWidth * _vm.Viewport.Duration;

    // ---- Maus / Tastatur -------------------------------------------------------------------------

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        // Umschalt + Rad bleibt beim ScrollViewer
        if (_vm == null || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        _vm.Zoom(e.Delta > 0 ? 0.8 : 1.25, TimeAt(e.GetPosition(this).X));
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_vm == null) return;
        Focus();
        if (e.ClickCount == 2)
        {
            _vm.PointA = _vm.PointB = null;
            _vm.Invalidate();
            return;
        }
        _dragStart = e.GetPosition(this);
        _dragLastX = _dragStart.Value.X;
        _dragging = false;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_vm == null) return;
        var position = e.GetPosition(this);

        if (_dragStart is { } start && e.LeftButton == MouseButtonState.Pressed)
        {
            if (!_dragging && Math.Abs(position.X - start.X) > 4) _dragging = true;
            if (_dragging)
            {
                var seconds = (_dragLastX - position.X) / PlotWidth * _vm.Viewport.Duration;
                _dragLastX = position.X;
                _vm.Pan(seconds);
                return;
            }
        }

        _vm.CursorTime = position.X >= AxisWidth ? TimeAt(position.X) : null;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var wasClick = _dragStart != null && !_dragging;
        _dragStart = null;
        ReleaseMouseCapture();
        if (!wasClick || _vm == null) return;

        var x = e.GetPosition(this).X;
        if (x < AxisWidth) return;
        // Ein Messpunkt soll nicht wegwandern: Live-Ansicht anhalten
        _vm.Held = true;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) _vm.PointB = TimeAt(x);
        else _vm.PointA = TimeAt(x);
        _vm.Invalidate();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        var x = e.GetPosition(this).X;
        if (_vm == null || x < AxisWidth) return;
        Focus();
        _vm.Held = true;
        _vm.PointB = TimeAt(x);
        _vm.Invalidate();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_vm == null) return;
        _vm.CursorTime = null;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_vm == null) return;
        switch (e.Key)
        {
            case Key.Space: _vm.HoldCommand.Execute(null); break;
            case Key.M: _vm.MarkerCommand.Execute(null); break;
            case Key.Escape:
                _vm.PointA = _vm.PointB = null;
                _vm.Invalidate();
                break;
            case Key.Left: _vm.Pan(-_vm.Viewport.Duration * 0.1); break;
            case Key.Right: _vm.Pan(_vm.Viewport.Duration * 0.1); break;
            default: return;
        }
        e.Handled = true;
    }

    // ---- Hilfen ----------------------------------------------------------------------------------

    private static string ColorKey(ScopeSignalInfo info) => info.Signal switch
    {
        ScopeSignal.GasRaw or ScopeSignal.GasCalibrated or ScopeSignal.GasOutput or ScopeSignal.GameGas => "GasColor",
        ScopeSignal.BrakeRaw or ScopeSignal.BrakeKg or ScopeSignal.BrakeCalibrated or ScopeSignal.BrakeOutput or ScopeSignal.GameBrake => "BrakeColor",
        ScopeSignal.ClutchRaw or ScopeSignal.ClutchCalibrated or ScopeSignal.ClutchOutput or ScopeSignal.GameClutch => "ClutchColor",
        _ => info.Group == ScopeGroup.Diagnostics ? "Accent" : "Warn",
    };

    private Brush Brush(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;

    private FormattedText Text(string text, string color, double size, bool bold) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            size, Brush(color), VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private double DrawText(DrawingContext dc, string text, Point at, string color, double size, bool bold = false)
    {
        var formatted = Text(text, color, size, bold);
        dc.DrawText(formatted, at);
        return formatted.Width;
    }

    private void DrawRight(DrawingContext dc, string text, double right, double top)
    {
        var formatted = Text(text, "TextMuted", 11, false);
        dc.DrawText(formatted, new Point(right - formatted.Width, top));
    }
}

/// <summary>Feste Zeitachse unter den Diagrammen (bleibt beim Scrollen stehen).</summary>
public sealed class ScopeTimeAxis : FrameworkElement
{
    public ScopeViewModel? Model { get; set; }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width, 20);

    protected override void OnRender(DrawingContext dc)
    {
        var vm = Model;
        var width = ActualWidth - ScopeChart.AxisWidth;
        if (vm == null || width < 40) return;

        var (from, to) = (vm.Viewport.Start, vm.Viewport.End);
        var step = ScopeViewport.GridStep(to - from, 8);
        var decimals = step >= 1 ? 0 : step >= 0.1 ? 1 : step >= 0.01 ? 2 : 3;
        var brush = TryFindResource("TextMuted") as Brush ?? Brushes.Gray;

        for (var t = Math.Ceiling(from / step) * step; t <= to; t += step)
        {
            var x = ScopeChart.AxisWidth + (t - from) / (to - from) * width;
            var text = new FormattedText(vm.TimeText(t, decimals), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var left = Math.Clamp(x - text.Width / 2, 0, Math.Max(0, ActualWidth - text.Width));
            dc.DrawText(text, new Point(left, 2));
        }
    }
}
