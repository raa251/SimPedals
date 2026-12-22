using SimPedals.Core.Models;

namespace SimPedals.Core.Calibration;

public enum CalibrationStep
{
    Idle,
    ReleasePedal,   // 1. Pedal loslassen (wartet auf Benutzer)
    CapturingMin,   // 2. Min erfassen
    PressPedal,     // 3. Pedal durchdruecken (wartet auf Benutzer)
    CapturingMax,   // 4. Max erfassen
    Review,         // 5. Werte pruefen / speichern
}

/// <summary>
/// Gefuehrter Kalibrierablauf fuer ein Pedal. Wird mit Rohwerten gefuettert, hat keinerlei UI-Abhaengigkeit.
/// Min = Median der Messung im losgelassenen Zustand.
/// Max = Mittel der 20 % Werte mit dem groessten Abstand zu Min (robust gegen kurzes Nachfedern/Zittern).
/// </summary>
public sealed class CalibrationSession
{
    private readonly List<double> _samples = new();

    public CalibrationSession(PedalKind pedal, int minSamples = 40, int maxSamples = 100)
    {
        Pedal = pedal;
        MinSamples = minSamples;
        MaxSamples = maxSamples;
    }

    public PedalKind Pedal { get; }
    public int MinSamples { get; }
    public int MaxSamples { get; }
    public CalibrationStep Step { get; private set; } = CalibrationStep.Idle;
    public double? MinRaw { get; private set; }
    public double? MaxRaw { get; private set; }

    /// <summary>Fortschritt des aktuellen Erfassungsschritts 0..1.</summary>
    public double Progress => Step switch
    {
        CalibrationStep.CapturingMin => Math.Min(1.0, _samples.Count / (double)MinSamples),
        CalibrationStep.CapturingMax => Math.Min(1.0, _samples.Count / (double)MaxSamples),
        _ => 0,
    };

    public void Start()
    {
        _samples.Clear();
        MinRaw = null;
        MaxRaw = null;
        Step = CalibrationStep.ReleasePedal;
    }

    public void Cancel()
    {
        _samples.Clear();
        Step = CalibrationStep.Idle;
    }

    /// <summary>Benutzer bestaetigt den aktuellen Schritt ("Erfassen").</summary>
    public void Advance()
    {
        switch (Step)
        {
            case CalibrationStep.ReleasePedal:
                _samples.Clear();
                Step = CalibrationStep.CapturingMin;
                break;
            case CalibrationStep.PressPedal:
                _samples.Clear();
                Step = CalibrationStep.CapturingMax;
                break;
        }
    }

    public void Feed(double raw)
    {
        if (!double.IsFinite(raw)) return;
        if (Step == CalibrationStep.CapturingMin)
        {
            _samples.Add(raw);
            if (_samples.Count >= MinSamples)
            {
                MinRaw = Median(_samples);
                _samples.Clear();
                Step = CalibrationStep.PressPedal;
            }
        }
        else if (Step == CalibrationStep.CapturingMax)
        {
            _samples.Add(raw);
            if (_samples.Count >= MaxSamples)
            {
                MaxRaw = FarEnd(_samples, MinRaw ?? _samples[0]);
                _samples.Clear();
                Step = CalibrationStep.Review;
            }
        }
    }

    /// <summary>Uebernimmt das Ergebnis, sofern es gueltig ist. Sonst Fehlertext und keine Aenderung.</summary>
    public bool TryApply(PedalCalibration target, out string? error)
    {
        error = null;
        if (Step != CalibrationStep.Review || MinRaw is null || MaxRaw is null)
        {
            error = "Die Kalibrierung ist noch nicht abgeschlossen.";
            return false;
        }

        var candidate = target.Clone();
        candidate.RawMin = Math.Round(MinRaw.Value);
        candidate.RawMax = Math.Round(MaxRaw.Value);
        var errors = candidate.Validate();
        if (errors.Count > 0)
        {
            error = Math.Abs(candidate.RawMax - candidate.RawMin) < PedalCalibration.MinSpan
                ? "Das Pedal wurde kaum bewegt. Bitte Kalibrierung wiederholen und das Pedal ganz durchdruecken."
                : string.Join(" ", errors);
            return false;
        }

        target.RawMin = candidate.RawMin;
        target.RawMax = candidate.RawMax;
        Step = CalibrationStep.Idle;
        return true;
    }

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }

    private static double FarEnd(List<double> values, double min)
    {
        var far = values.OrderByDescending(v => Math.Abs(v - min)).ToArray();
        var take = Math.Max(1, far.Length / 5);
        return far.Take(take).Average();
    }
}

/// <summary>Lernt waehrend der Benutzung Min/Max (Auto-Bereich).</summary>
public sealed class AutoRangeTracker
{
    public double? Min { get; private set; }
    public double? Max { get; private set; }

    public void Reset()
    {
        Min = null;
        Max = null;
    }

    public void Feed(double raw)
    {
        if (!double.IsFinite(raw)) return;
        Min = Min is null ? raw : Math.Min(Min.Value, raw);
        Max = Max is null ? raw : Math.Max(Max.Value, raw);
    }
}

/// <summary>Loadcell-Kalibrierung mit bekanntem Gewicht.</summary>
public static class LoadcellCalibration
{
    public const double MinDeltaCounts = 50;

    /// <summary>Counts pro kg aus Rohwert ohne Last, Rohwert mit Gewicht und Gewicht in kg.</summary>
    public static bool TryComputeCountsPerKg(double rawUnloaded, double rawLoaded, double knownKg, out double countsPerKg, out string? error)
    {
        countsPerKg = 0;
        error = null;
        if (!double.IsFinite(rawUnloaded) || !double.IsFinite(rawLoaded)) { error = "Ungueltige Messwerte."; return false; }
        if (!double.IsFinite(knownKg) || knownKg <= 0) { error = "Das Gewicht muss groesser als 0 kg sein."; return false; }
        var delta = rawLoaded - rawUnloaded;
        if (Math.Abs(delta) < MinDeltaCounts) { error = "Zu wenig Unterschied zwischen den Messungen. Gewicht wirklich aufgelegt?"; return false; }
        countsPerKg = Math.Abs(delta) / knownKg;
        return true;
    }
}
