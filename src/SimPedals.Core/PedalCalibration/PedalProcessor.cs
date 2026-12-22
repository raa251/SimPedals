using SimPedals.Core.Models;

namespace SimPedals.Core.Calibration;

/// <summary>Rechnet Rohwerte mit einer <see cref="PedalCalibration"/> in eine Achsenposition 0..1 um.</summary>
public static class PedalProcessor
{
    /// <summary>
    /// Ungueltige Kalibrierungen liefern 0 (sichere Ausgabe statt unvorhersehbarer Werte).
    /// </summary>
    public static double Apply(PedalCalibration c, double raw)
    {
        if (!double.IsFinite(raw)) return 0;
        var span = c.RawMax - c.RawMin;
        if (!double.IsFinite(span) || Math.Abs(span) < PedalCalibration.MinSpan) return 0;

        var x = Clamp01((raw - c.RawMin) / span);
        if (c.Invert) x = 1 - x;

        var lo = Math.Clamp(c.DeadzoneStart, 0, 0.9);
        var hi = Math.Min(Math.Clamp(c.Saturation, 0.1, 1.0), 1 - Math.Clamp(c.DeadzoneEnd, 0, 0.9));
        if (hi - lo < 0.01) hi = Math.Min(1.0, lo + 0.01);
        x = Clamp01((x - lo) / (hi - lo));

        var sens = Math.Clamp(c.Sensitivity, 0.1, 10);
        if (Math.Abs(sens - 1.0) > 1e-9) x = Math.Pow(x, 1.0 / sens);

        return Clamp01(ApplyCurve(c.Curve, x));
    }

    /// <summary>Stueckweise lineare Kennlinie; (0,0) und (1,1) sind implizit vorhanden.</summary>
    public static double ApplyCurve(CurvePoint[] points, double x)
    {
        if (points.Length == 0) return x;

        var pts = new List<CurvePoint>(points.Length + 2);
        foreach (var p in points) if (double.IsFinite(p.X) && double.IsFinite(p.Y)) pts.Add(new CurvePoint(Clamp01(p.X), Clamp01(p.Y)));
        pts.Sort((a, b) => a.X.CompareTo(b.X));
        if (pts.Count == 0 || pts[0].X > 0) pts.Insert(0, new CurvePoint(0, 0));
        if (pts[^1].X < 1) pts.Add(new CurvePoint(1, 1));

        for (var i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1];
            var b = pts[i];
            if (x <= b.X)
            {
                var dx = b.X - a.X;
                if (dx < 1e-9) return b.Y;
                return a.Y + (b.Y - a.Y) * ((x - a.X) / dx);
            }
        }
        return pts[^1].Y;
    }

    /// <summary>Abtastpunkte fuer die Kennlinien-Vorschau (nur Kennlinie + Empfindlichkeit + Deadzones, ohne Rohwert).</summary>
    public static (double X, double Y)[] SampleCurve(PedalCalibration c, int count = 65)
    {
        var result = new (double, double)[count];
        // Rohwert so waehlen, dass x genau dem Pedalweg entspricht
        var span = c.RawMax - c.RawMin;
        if (Math.Abs(span) < PedalCalibration.MinSpan)
        {
            for (var i = 0; i < count; i++) result[i] = ((double)i / (count - 1), 0);
            return result;
        }
        for (var i = 0; i < count; i++)
        {
            var t = (double)i / (count - 1);
            var raw = c.Invert ? c.RawMax - span * t : c.RawMin + span * t;
            result[i] = (t, Apply(c, raw));
        }
        return result;
    }

    public static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
}

/// <summary>Optionaler Glaettungs- und Spitzenfilter pro Achse. Nicht threadsicher (ein Aufrufer).</summary>
public sealed class AxisFilter
{
    private double _acceptedIn;
    private bool _hasIn;
    private int _spikeRun;
    private double _out;
    private bool _hasOut;

    /// <summary>0 = keine Glaettung, bis 0.98 = sehr traege (EMA-Faktor).</summary>
    public double Smoothing { get; set; }

    public bool SpikeFilter { get; set; }

    /// <summary>Sprung (0..1), ab dem ein Wert als Spitze gilt. Hoechstens 2 Werte in Folge werden verworfen.</summary>
    public double SpikeThreshold { get; set; } = 0.35;

    public void Reset()
    {
        _hasIn = false;
        _hasOut = false;
        _spikeRun = 0;
    }

    public double Process(double value)
    {
        if (!double.IsFinite(value)) value = _hasOut ? _out : 0;
        value = PedalProcessor.Clamp01(value);

        var accepted = value;
        if (SpikeFilter && _hasIn && Math.Abs(value - _acceptedIn) > SpikeThreshold && _spikeRun < 2)
        {
            _spikeRun++;
            accepted = _acceptedIn;
        }
        else
        {
            _spikeRun = 0;
        }
        _acceptedIn = accepted;
        _hasIn = true;

        var a = Math.Clamp(Smoothing, 0, 0.98);
        _out = _hasOut && a > 0 ? _out + (1 - a) * (accepted - _out) : accepted;
        _hasOut = true;
        return _out;
    }
}
