namespace SimPedals.Core.Scope;

/// <summary>Gemeinsame Zeitachse aller Diagramme: sichtbarer Ausschnitt, Zoom und Verschieben.</summary>
public sealed class ScopeViewport
{
    public const double MinDuration = 0.1;
    public const double MaxDuration = 3600;

    private double _duration = 10;

    /// <summary>Sichtbare Zeitspanne in Sekunden.</summary>
    public double Duration
    {
        get => _duration;
        set => _duration = double.IsFinite(value) ? Math.Clamp(value, MinDuration, MaxDuration) : _duration;
    }

    /// <summary>Rechter Rand des Ausschnitts.</summary>
    public double End { get; set; }

    public double Start => End - Duration;

    /// <summary>Zoomt so, dass der Zeitpunkt <paramref name="anchor"/> an derselben Bildposition bleibt.</summary>
    public void Zoom(double factor, double anchor)
    {
        var fraction = (anchor - Start) / Duration;
        Duration *= factor;
        End = anchor + (1 - fraction) * Duration;
    }

    public void Pan(double seconds) => End += seconds;

    /// <summary>Haelt den Ausschnitt innerhalb der aufgezeichneten Daten.</summary>
    public void Constrain(double first, double last)
    {
        if (End > last) End = last;
        if (Start < first) End = Math.Min(last, first + Duration);
    }

    /// <summary>Rasterabstand der Zeitachse (1-2-5-Folge) fuer ungefaehr <paramref name="lines"/> Linien.</summary>
    public static double GridStep(double duration, int lines)
    {
        var raw = duration / Math.Max(1, lines);
        var pow = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (var m in new[] { 1.0, 2.0, 5.0 })
            if (m * pow >= raw) return m * pow;
        return 10 * pow;
    }
}
