using SimPedals.Core.Telemetry;

namespace SimPedals.Core.Haptics;

/// <summary>Eingangsdaten eines Berechnungsschritts. Pedalwerte 0..1, null = nicht verfuegbar.</summary>
public sealed record HapticInput(
    bool DeviceConnected,
    double? BrakePedal,
    double? GasPedal,
    double? ClutchPedal,
    TelemetrySnapshot? Telemetry,
    double NowSeconds);

public readonly record struct MotorOutput(byte Value, double Percent)
{
    public bool Active => Value > 0;
}

public sealed record HapticOutput(MotorOutput Brake, MotorOutput Gas, MotorOutput Clutch)
{
    public static readonly HapticOutput Off = new(default, default, default);
}

/// <summary>
/// Berechnet die drei Motorwerte (0..255). Sicherheitsregeln:
/// nicht verbunden, Hauptschalter aus oder Motor aus = 0; Kupplungsmotor ohne Kupplung = 0;
/// Telemetrie-Effekte nur im Zustand "Receiving" und nur aus tatsaechlich gelieferten Werten.
/// Kupplungs-Schleifpunkt arbeitet ausschliesslich mit der gemessenen Pedalposition (also auch ohne Spiel).
/// </summary>
public sealed class HapticEngine
{
    private readonly object _lock = new();
    private readonly Dictionary<MotorId, double> _testUntil = new();
    private int? _lastGear;
    private double _shiftPulseUntil;

    /// <summary>Startet einen Test: der Motor laeuft mit voller (begrenzter) Staerke fuer die angegebene Dauer.</summary>
    public void StartTest(MotorId motor, double nowSeconds, double durationSeconds = 1.5)
    {
        lock (_lock) _testUntil[motor] = nowSeconds + durationSeconds;
    }

    public void StopTests()
    {
        lock (_lock) _testUntil.Clear();
    }

    public bool IsTesting(MotorId motor, double nowSeconds)
    {
        lock (_lock) return _testUntil.TryGetValue(motor, out var until) && nowSeconds < until;
    }

    public HapticOutput Compute(HapticSettings s, HapticInput input)
    {
        var data = input.Telemetry is { State: TelemetryState.Receiving } t ? t.Data : null;
        TrackGear(s, data, input.NowSeconds);

        if (!input.DeviceConnected || !s.MasterEnabled) return HapticOutput.Off;

        var cap = Math.Clamp(s.GlobalMaxIntensity, 0, 100);
        var now = input.NowSeconds;

        var brake = Finish(s.Brake, BrakeLevel(s.Brake, input, data), MotorId.Brake, cap, now);
        var gas = Finish(s.Gas, GasLevel(s.Gas, data), MotorId.Gas, cap, now);

        // Kupplung nicht angeschlossen = Motor deaktiviert (auch Test und Schaltimpuls)
        var clutch = input.ClutchPedal == null
            ? default
            : Finish(s.Clutch, ClutchLevel(s.Clutch, input, now), MotorId.Clutch, cap, now);

        return new HapticOutput(brake, gas, clutch);
    }

    // ---- Effekte -> Prozentwert (0 = kein Effekt) -------------------------------------------------

    private static double BrakeLevel(BrakeMotorSettings m, HapticInput input, TelemetryData? data)
    {
        double level = 0;

        // ABS: nur wenn das Spiel die Information tatsaechlich liefert
        if (data?.AbsActive == true)
        {
            var strength = data.AbsStrength ?? 1.0;
            if (strength >= m.AbsThreshold && strength > 0) level = Shape(m, strength);
        }

        // Optional: starkes Bremsen, aus der gemessenen Pedalposition (funktioniert ohne Spiel)
        if (m.HardBrakingEnabled && input.BrakePedal is { } b && b >= m.HardBrakingThreshold)
            level = Math.Max(level, Scale(m, m.HardBrakingIntensity));

        return level;
    }

    private static double GasLevel(GasMotorSettings m, TelemetryData? data)
    {
        double level = 0;

        if (data?.TcActive == true)
        {
            var strength = data.TcStrength ?? 1.0;
            if (strength >= m.TcThreshold && strength > 0) level = Shape(m, strength);
        }

        if (m.WheelspinEnabled && data?.WheelSlip is { } slip && slip >= m.WheelspinThreshold)
        {
            // Staerke steigt von der Schwelle bis zum Doppelten der Schwelle auf 100 %
            var over = m.WheelspinThreshold > 0 ? (slip - m.WheelspinThreshold) / m.WheelspinThreshold : 1;
            level = Math.Max(level, Shape(m, Math.Clamp(0.3 + 0.7 * over, 0, 1)));
        }

        return level;
    }

    private double ClutchLevel(ClutchMotorSettings m, HapticInput input, double now)
    {
        double level = 0;
        var p = input.ClutchPedal ?? 0;

        // Schleifpunkt: dreieckiges Fenster um den Schleifpunkt (nur Pedalposition)
        if (m.BiteWidth > 0)
        {
            var distance = Math.Abs(p - m.BitePoint);
            var strength = 1 - distance / m.BiteWidth;
            if (strength > 0) level = Shape(m, strength);
        }

        if (m.FullPressEnabled && p >= m.FullPressThreshold)
            level = Math.Max(level, Scale(m, m.FullPressIntensity));

        if (m.ShiftPulseEnabled)
        {
            lock (_lock)
            {
                if (now < _shiftPulseUntil) level = Math.Max(level, Scale(m, 100));
            }
        }

        return level;
    }

    private void TrackGear(HapticSettings s, TelemetryData? data, double now)
    {
        lock (_lock)
        {
            if (data?.Gear is not { } gear)
            {
                _lastGear = null; // ohne gueltige Telemetrie keine Vergleiche (kein falscher Impuls nach Pause)
                return;
            }

            if (_lastGear is { } last && last != gear && s.Clutch.ShiftPulseEnabled)
                _shiftPulseUntil = now + Math.Max(0, s.Clutch.ShiftPulseMs) / 1000.0;
            _lastGear = gear;
        }
    }

    // ---- Formung / Ausgabe ------------------------------------------------------------------------

    /// <summary>Effektstaerke 0..1 -> Prozent mit Reaktionskurve, Mindest-/Maximalwert und Intensitaet.</summary>
    private static double Shape(MotorSettingsBase m, double strength)
    {
        var s = Math.Clamp(strength, 0, 1);
        var response = Math.Clamp(m.Response, 0.2, 5);
        s = Math.Pow(s, response);
        var min = Math.Clamp(m.MinIntensity, 0, 100);
        var max = Math.Clamp(Math.Max(m.MaxIntensity, min), 0, 100);
        var level = min + (max - min) * s;
        return level * Math.Clamp(m.Intensity, 0, 100) / 100.0;
    }

    /// <summary>Fester Prozentwert (Zusatzeffekte), ebenfalls durch Intensitaet und Maximum begrenzt.</summary>
    private static double Scale(MotorSettingsBase m, double percent)
    {
        var max = Math.Clamp(m.MaxIntensity, 0, 100);
        return Math.Min(Math.Clamp(percent, 0, 100), max) * Math.Clamp(m.Intensity, 0, 100) / 100.0;
    }

    private MotorOutput Finish(MotorSettingsBase m, double level, MotorId id, double cap, double now)
    {
        // Test laeuft unabhaengig vom Spiel, aber nur wenn der Motor aktiviert ist
        if (m.Enabled && IsTesting(id, now)) level = Math.Max(level, Scale(m, 100));

        if (!m.Enabled || level <= 0) return default;

        // Pulsieren (Rechteck, 50 % Tastverhaeltnis)
        if (m.FrequencyHz > 0.01)
        {
            var phase = now * m.FrequencyHz % 1.0;
            if (phase >= 0.5) return default;
        }

        var percent = Math.Min(level, cap);
        var value = (byte)Math.Clamp((int)Math.Round(percent / 100.0 * 255.0), 0, 255);
        return new MotorOutput(value, percent);
    }
}
