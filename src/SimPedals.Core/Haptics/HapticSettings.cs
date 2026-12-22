namespace SimPedals.Core.Haptics;

public enum MotorId { Brake, Gas, Clutch }

/// <summary>Gemeinsame Einstellungen jedes Motors. Prozentwerte 0..100.</summary>
public abstract class MotorSettingsBase
{
    public bool Enabled { get; set; } = true;

    /// <summary>Gesamtstaerke ("Intensitaet") dieses Motors.</summary>
    public double Intensity { get; set; } = 100;

    /// <summary>Kleinster Wert, bei dem der Motor sicher anlaeuft (gilt nur, wenn ein Effekt aktiv ist).</summary>
    public double MinIntensity { get; set; } = 25;

    /// <summary>Obergrenze dieses Motors.</summary>
    public double MaxIntensity { get; set; } = 100;

    /// <summary>Pulsfrequenz in Hz (0 = Dauervibration). Ob der Motor sie darstellen kann, haengt von Motor und Firmware ab.</summary>
    public double FrequencyHz { get; set; } = 12;

    /// <summary>Reaktionsstaerke/-kurve: 1 = linear, &gt;1 erst bei hoher Effektstaerke kraeftig, &lt;1 schon frueh kraeftig.</summary>
    public double Response { get; set; } = 1.0;
}

public sealed class BrakeMotorSettings : MotorSettingsBase
{
    /// <summary>ABS-Staerke (0..1), ab der Vibration entsteht.</summary>
    public double AbsThreshold { get; set; } = 0.05;

    public bool HardBrakingEnabled { get; set; }

    /// <summary>Pedalposition (0..1), ab der "starkes Bremsen" erkannt wird.</summary>
    public double HardBrakingThreshold { get; set; } = 0.85;

    public double HardBrakingIntensity { get; set; } = 30;
}

public sealed class GasMotorSettings : MotorSettingsBase
{
    public double TcThreshold { get; set; } = 0.05;

    /// <summary>Wheelspin-Feedback aus dem Radschlupf (nur ACC, Bedeutung der Werte nicht offiziell dokumentiert).</summary>
    public bool WheelspinEnabled { get; set; }

    public double WheelspinThreshold { get; set; } = 0.5;
}

public sealed class ClutchMotorSettings : MotorSettingsBase
{
    /// <summary>Schleifpunkt als Pedalposition 0..1 (0 = nicht getreten).</summary>
    public double BitePoint { get; set; } = 0.5;

    /// <summary>Breite des Schleifpunkt-Fensters (Pedalweg-Anteil, je Seite).</summary>
    public double BiteWidth { get; set; } = 0.12;

    public bool FullPressEnabled { get; set; }
    public double FullPressThreshold { get; set; } = 0.95;
    public double FullPressIntensity { get; set; } = 30;

    public bool ShiftPulseEnabled { get; set; }
    public double ShiftPulseMs { get; set; } = 120;
}

public sealed class HapticSettings
{
    /// <summary>Hauptschalter: aus = alle Motoren immer 0.</summary>
    public bool MasterEnabled { get; set; } = true;

    /// <summary>Sicherheitsbegrenzung fuer alle Motoren.</summary>
    public double GlobalMaxIntensity { get; set; } = 80;

    public BrakeMotorSettings Brake { get; set; } = new();
    public GasMotorSettings Gas { get; set; } = new();
    public ClutchMotorSettings Clutch { get; set; } = new();
}
