namespace SimPedals.Core.Scope;

/// <summary>Alle aufgezeichneten Signale. Die Reihenfolge ist der Spaltenindex im Puffer und in der CSV-Datei.</summary>
public enum ScopeSignal
{
    // Eingaenge vom ESP32
    GasRaw, BrakeRaw, ClutchRaw, BrakeKg,
    // Nach Kalibrierung, vor Glaettung/Spitzenfilter
    GasCalibrated, BrakeCalibrated, ClutchCalibrated,
    // Ausgaenge an den Gamecontroller
    GasOutput, BrakeOutput, ClutchOutput,
    // Ausgaenge an die Motoren
    MotorBrake, MotorGas, MotorClutch,
    // Spiel-Telemetrie
    GameGas, GameBrake, GameClutch, GameAbs, GameTc, GameSpeed, GameGear, GameWheelSlip,
    // Diagnose
    DataAge, PacketInterval, DataRate, LinesPerRead, DeviceInterval, LostPackets,
}

public enum ScopeGroup { Input, Calibrated, Output, Motor, Game, Diagnostics }

/// <summary>Beschreibung eines Signals. Min/Max = fester Anzeigebereich (wenn "Y automatisch" aus ist).</summary>
public sealed record ScopeSignalInfo(
    ScopeSignal Signal, ScopeGroup Group, string Unit, double Min, double Max, int Decimals, bool DefaultVisible, bool Step = false)
{
    public string NameKey => "scope.sig." + Signal;
}

public static class ScopeSignals
{
    public static readonly int Count = Enum.GetValues<ScopeSignal>().Length;

    public static IReadOnlyList<ScopeSignalInfo> All { get; } = new ScopeSignalInfo[]
    {
        new(ScopeSignal.GasRaw, ScopeGroup.Input, "", 0, 4095, 0, true),
        new(ScopeSignal.BrakeRaw, ScopeGroup.Input, "", 0, 1_000_000, 0, true),
        new(ScopeSignal.ClutchRaw, ScopeGroup.Input, "", 0, 4095, 0, false),
        new(ScopeSignal.BrakeKg, ScopeGroup.Input, "kg", 0, 100, 2, false),

        new(ScopeSignal.GasCalibrated, ScopeGroup.Calibrated, "%", 0, 100, 1, false),
        new(ScopeSignal.BrakeCalibrated, ScopeGroup.Calibrated, "%", 0, 100, 1, false),
        new(ScopeSignal.ClutchCalibrated, ScopeGroup.Calibrated, "%", 0, 100, 1, false),

        new(ScopeSignal.GasOutput, ScopeGroup.Output, "%", 0, 100, 1, true),
        new(ScopeSignal.BrakeOutput, ScopeGroup.Output, "%", 0, 100, 1, true),
        new(ScopeSignal.ClutchOutput, ScopeGroup.Output, "%", 0, 100, 1, false),

        new(ScopeSignal.MotorBrake, ScopeGroup.Motor, "PWM", 0, 255, 0, true, true),
        new(ScopeSignal.MotorGas, ScopeGroup.Motor, "PWM", 0, 255, 0, false, true),
        new(ScopeSignal.MotorClutch, ScopeGroup.Motor, "PWM", 0, 255, 0, false, true),

        new(ScopeSignal.GameGas, ScopeGroup.Game, "%", 0, 100, 1, false),
        new(ScopeSignal.GameBrake, ScopeGroup.Game, "%", 0, 100, 1, false),
        new(ScopeSignal.GameClutch, ScopeGroup.Game, "%", 0, 100, 1, false),
        new(ScopeSignal.GameAbs, ScopeGroup.Game, "%", 0, 100, 0, false, true),
        new(ScopeSignal.GameTc, ScopeGroup.Game, "%", 0, 100, 0, false, true),
        new(ScopeSignal.GameSpeed, ScopeGroup.Game, "km/h", 0, 350, 0, false),
        new(ScopeSignal.GameGear, ScopeGroup.Game, "", 0, 10, 0, false, true),
        new(ScopeSignal.GameWheelSlip, ScopeGroup.Game, "", 0, 10, 2, false),

        new(ScopeSignal.DataAge, ScopeGroup.Diagnostics, "ms", 0, 200, 0, false),
        new(ScopeSignal.PacketInterval, ScopeGroup.Diagnostics, "ms", 0, 100, 1, false, true),
        new(ScopeSignal.DataRate, ScopeGroup.Diagnostics, "Hz", 0, 100, 1, false, true),
        new(ScopeSignal.LinesPerRead, ScopeGroup.Diagnostics, "", 0, 10, 0, false, true),
        new(ScopeSignal.DeviceInterval, ScopeGroup.Diagnostics, "ms", 0, 100, 0, false, true),
        new(ScopeSignal.LostPackets, ScopeGroup.Diagnostics, "", 0, 100, 0, false, true),
    };

    public static ScopeSignalInfo Info(ScopeSignal s) => All[(int)s];
}

public enum ScopeEventKind { ConnectionLost, ConnectionRestored, DataGap, Hx711NotReady, Spike, TelemetryLost, Marker }

/// <summary>Ereignis auf der gemeinsamen Zeitachse. Time = Sekunden seit Programmstart; Signal nur bei Spitzen.</summary>
public sealed record ScopeEvent(double Time, ScopeEventKind Kind, ScopeSignal? Signal = null);

/// <summary>Zustaende zu einem Messpunkt, aus denen Ereignisse erkannt werden.</summary>
public readonly record struct ScopeFlags(bool Connected, bool Hx711Ready, bool Hx711Slow, bool TelemetryReceiving);
