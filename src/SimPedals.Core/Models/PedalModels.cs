namespace SimPedals.Core.Models;

public enum PedalKind { Gas, Brake, Clutch }

/// <summary>Stuetzpunkt einer benutzerdefinierten Kennlinie (Eingang X, Ausgang Y, jeweils 0..1).</summary>
public readonly record struct CurvePoint(double X, double Y);

/// <summary>
/// Kalibrierung eines Pedals. Alle Bruchteile sind 0..1 bezogen auf den Pedalweg.
/// Verarbeitungsreihenfolge: Min/Max -> Invertierung -> Deadzones/Saettigung -> Empfindlichkeit -> Kennlinie.
/// </summary>
public sealed class PedalCalibration
{
    /// <summary>Kleinste erlaubte Spannweite zwischen Min und Max (Rohwert-Counts).</summary>
    public const double MinSpan = 20;

    public double RawMin { get; set; } = 300;
    public double RawMax { get; set; } = 3800;

    /// <summary>Deadzone am Anfang des Pedalwegs.</summary>
    public double DeadzoneStart { get; set; } = 0.02;

    /// <summary>Deadzone am Ende (100 % wird schon bei 1 - DeadzoneEnd erreicht).</summary>
    public double DeadzoneEnd { get; set; } = 0.0;

    /// <summary>Pedalweg-Anteil, ab dem die Ausgabe 100 % erreicht (1.0 = kein Effekt).</summary>
    public double Saturation { get; set; } = 1.0;

    public bool Invert { get; set; }

    /// <summary>1.0 = linear; &gt;1 spricht frueher an, &lt;1 spaeter.</summary>
    public double Sensitivity { get; set; } = 1.0;

    /// <summary>Optionale eigene Kennlinie. Leer = keine. Als Array, damit sie atomar ersetzt werden kann.</summary>
    public CurvePoint[] Curve { get; set; } = Array.Empty<CurvePoint>();

    public PedalCalibration Clone() => new()
    {
        RawMin = RawMin,
        RawMax = RawMax,
        DeadzoneStart = DeadzoneStart,
        DeadzoneEnd = DeadzoneEnd,
        Saturation = Saturation,
        Invert = Invert,
        Sensitivity = Sensitivity,
        Curve = (CurvePoint[])Curve.Clone(),
    };

    /// <summary>Liefert Fehlertexte; leere Liste = gueltig.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!double.IsFinite(RawMin) || !double.IsFinite(RawMax)) errors.Add("Min/Max sind keine gueltigen Zahlen.");
        else if (Math.Abs(RawMax - RawMin) < MinSpan) errors.Add($"Min und Max muessen mindestens {MinSpan:0} Counts auseinanderliegen.");

        if (!InRange(DeadzoneStart, 0, 0.9)) errors.Add("Deadzone Anfang muss 0..0.9 sein.");
        if (!InRange(DeadzoneEnd, 0, 0.9)) errors.Add("Deadzone Ende muss 0..0.9 sein.");
        if (!InRange(Saturation, 0.1, 1.0)) errors.Add("Saettigung muss 0.1..1.0 sein.");
        else if (InRange(DeadzoneStart, 0, 0.9) && InRange(DeadzoneEnd, 0, 0.9))
        {
            var top = Math.Min(Saturation, 1 - DeadzoneEnd);
            if (top - DeadzoneStart < 0.05) errors.Add("Deadzones und Saettigung lassen keinen nutzbaren Pedalweg uebrig.");
        }
        if (!InRange(Sensitivity, 0.1, 10)) errors.Add("Empfindlichkeit muss 0.1..10 sein.");

        foreach (var p in Curve)
        {
            if (!InRange(p.X, 0, 1) || !InRange(p.Y, 0, 1))
            {
                errors.Add("Kennlinienpunkte muessen im Bereich 0..1 liegen.");
                break;
            }
        }
        return errors;
    }

    public bool IsValid => Validate().Count == 0;

    private static bool InRange(double v, double lo, double hi) => double.IsFinite(v) && v >= lo && v <= hi;
}

/// <summary>Letzte vom ESP32 gemeldeten Pedalwerte (50 Hz).</summary>
public sealed record DeviceTelemetry(
    int GasRaw,
    int GasAxis,
    int ClutchRaw,
    bool ClutchPresent,
    int ClutchAxis,
    int BrakeRaw,
    double BrakeKg,
    int BrakeAxis,
    bool Hx711Ready,
    DateTime ReceivedUtc,
    double Hx711Rate = 0, // Hz, 0 = unbekannt
    long Sequence = -1,   // Paketzaehler des ESP32, -1 = unbekannt
    long DeviceMs = -1);  // millis() des ESP32 beim Senden, -1 = unbekannt
