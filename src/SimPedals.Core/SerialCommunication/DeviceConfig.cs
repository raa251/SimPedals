using SimPedals.Core.Models;

namespace SimPedals.Core.SerialCommunication;

/// <summary>Konfiguration der ESP32-Firmware (JSON-Felder siehe docs/PROTOCOL.md).</summary>
public sealed class DeviceConfig
{
    public int GasMin { get; set; } = 300;
    public int GasMax { get; set; } = 3800;
    public double GasDeadzone { get; set; } = 0.02;
    public bool GasInvert { get; set; }

    public int ClutchMin { get; set; } = 300;
    public int ClutchMax { get; set; } = 3800;
    public double ClutchDeadzone { get; set; } = 0.02;
    public bool ClutchInvert { get; set; }

    public int BrakeMin { get; set; }
    public int BrakeMax { get; set; } = 100000;
    public double BrakeDeadzone { get; set; } = 0.01;
    public bool BrakeInvert { get; set; }

    public double LoadcellCountsPerKg { get; set; } = 1000;

    /// <summary>Baut die Firmware-Konfiguration aus den PC-Kalibrierungen (die Firmware kennt nur eine Deadzone).</summary>
    public static DeviceConfig FromCalibrations(PedalCalibration gas, PedalCalibration clutch, PedalCalibration brake, double countsPerKg) => new()
    {
        GasMin = ToInt(gas.RawMin),
        GasMax = ToInt(gas.RawMax),
        GasDeadzone = gas.DeadzoneStart,
        GasInvert = gas.Invert,
        ClutchMin = ToInt(clutch.RawMin),
        ClutchMax = ToInt(clutch.RawMax),
        ClutchDeadzone = clutch.DeadzoneStart,
        ClutchInvert = clutch.Invert,
        BrakeMin = ToInt(brake.RawMin),
        BrakeMax = ToInt(brake.RawMax),
        BrakeDeadzone = brake.DeadzoneStart,
        BrakeInvert = brake.Invert,
        LoadcellCountsPerKg = countsPerKg,
    };

    /// <summary>
    /// Uebernimmt die Firmware-Konfiguration in die PC-Kalibrierungen. Nichts wird veraendert,
    /// wenn ein Ergebnis ungueltig waere; dann stehen die Fehler in <paramref name="errors"/>.
    /// </summary>
    public bool TryApplyTo(PedalCalibration gas, PedalCalibration clutch, PedalCalibration brake, out double countsPerKg, out IReadOnlyList<string> errors)
    {
        var g = gas.Clone();
        var c = clutch.Clone();
        var b = brake.Clone();
        (g.RawMin, g.RawMax, g.DeadzoneStart, g.Invert) = (GasMin, GasMax, GasDeadzone, GasInvert);
        (c.RawMin, c.RawMax, c.DeadzoneStart, c.Invert) = (ClutchMin, ClutchMax, ClutchDeadzone, ClutchInvert);
        (b.RawMin, b.RawMax, b.DeadzoneStart, b.Invert) = (BrakeMin, BrakeMax, BrakeDeadzone, BrakeInvert);

        var list = new List<string>();
        foreach (var e in g.Validate()) list.Add("Gas: " + e);
        foreach (var e in c.Validate()) list.Add("Kupplung: " + e);
        foreach (var e in b.Validate()) list.Add("Bremse: " + e);
        if (!double.IsFinite(LoadcellCountsPerKg) || LoadcellCountsPerKg <= 0) list.Add("Loadcell: counts pro kg ungueltig.");

        errors = list;
        countsPerKg = LoadcellCountsPerKg;
        if (list.Count > 0) return false;

        CopyInto(g, gas);
        CopyInto(c, clutch);
        CopyInto(b, brake);
        return true;
    }

    private static void CopyInto(PedalCalibration from, PedalCalibration to)
    {
        to.RawMin = from.RawMin;
        to.RawMax = from.RawMax;
        to.DeadzoneStart = from.DeadzoneStart;
        to.Invert = from.Invert;
    }

    private static int ToInt(double v) => (int)Math.Clamp(Math.Round(v), int.MinValue, int.MaxValue);
}
