using SimPedals.Core.GameController;
using SimPedals.Core.Haptics;
using SimPedals.Core.Models;
using SimPedals.Core.Settings;
using SimPedals.Core.Telemetry;

namespace SimPedals.Core.Profiles;

public sealed class FilterSettings
{
    /// <summary>0 = aus .. 0.98 = sehr traege.</summary>
    public double Smoothing { get; set; }
    public bool SpikeFilter { get; set; }
    public double SpikeThreshold { get; set; } = 0.35;
}

public sealed class TelemetryProfileSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Nach dieser Zeit ohne neue Daten gilt die Telemetrie als veraltet.</summary>
    public double StaleSeconds { get; set; } = 1.0;
}

/// <summary>Alles, was ein Profil speichert (Kalibrierung, Kennlinien, Mapping, Motoren, Telemetrie).</summary>
public sealed class Profile
{
    public string Name { get; set; } = "Neues Profil";
    public string Description { get; set; } = "";

    public PedalCalibration Gas { get; set; } = new();
    public PedalCalibration Brake { get; set; } = new() { RawMin = 0, RawMax = 100000, DeadzoneStart = 0.01 };
    public PedalCalibration Clutch { get; set; } = new();

    /// <summary>false = Kupplung ignorieren, auch wenn sie erkannt wird.</summary>
    public bool ClutchEnabled { get; set; } = true;

    public double LoadcellCountsPerKg { get; set; } = 1000;

    /// <summary>true, sobald die Loadcell mit einem bekannten Gewicht kalibriert wurde (dann wird kg angezeigt).</summary>
    public bool LoadcellCalibrated { get; set; }

    public FilterSettings Filter { get; set; } = new();
    public ControllerMapping Mapping { get; set; } = new();
    public HapticSettings Haptics { get; set; } = new();
    public TelemetryProfileSettings Telemetry { get; set; } = new();

    /// <summary>Wird dieses Spiel erkannt und die automatische Profilwahl ist an, wird das Profil aktiviert.</summary>
    public GameKind AutoSelectGame { get; set; } = GameKind.None;

    public PedalCalibration Calibration(PedalKind kind) => kind switch
    {
        PedalKind.Gas => Gas,
        PedalKind.Brake => Brake,
        _ => Clutch,
    };

    public Profile Clone(string? newName = null)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(this, JsonStore.Options);
        var copy = System.Text.Json.JsonSerializer.Deserialize<Profile>(json, JsonStore.Options)!;
        if (newName != null) copy.Name = newName;
        return copy;
    }

    /// <summary>Alle Kalibrierungsfehler als lesbare Liste (leer = in Ordnung).</summary>
    public IReadOnlyList<string> ValidationErrors()
    {
        var list = new List<string>();
        foreach (var e in Gas.Validate()) list.Add("Gas: " + e);
        foreach (var e in Brake.Validate()) list.Add("Bremse: " + e);
        if (ClutchEnabled) foreach (var e in Clutch.Validate()) list.Add("Kupplung: " + e);
        if (!Mapping.IsValid) list.Add("Gamecontroller: ungueltige Achsenzuordnung.");
        return list;
    }

    /// <summary>Standardprofile beim ersten Start.</summary>
    public static IReadOnlyList<Profile> CreateDefaults()
    {
        var general = new Profile { Name = "Allgemeines Pedalprofil", Description = "Neutrale Grundeinstellung." };

        var gt3 = new Profile { Name = "ACC GT3", Description = "GT3 mit ABS und TC.", AutoSelectGame = GameKind.AssettoCorsaCompetizione };
        gt3.Haptics.Brake.FrequencyHz = 15;
        gt3.Haptics.Clutch.ShiftPulseEnabled = false;

        var ac = new Profile { Name = "Assetto Corsa", Description = "Assetto Corsa (UDP-Telemetrie, nur ABS/TC-Flags).", AutoSelectGame = GameKind.AssettoCorsa };

        var f1 = new Profile { Name = "F1", Description = "Formel-Fahrzeuge ohne ABS." };
        f1.Haptics.Brake.Enabled = false;
        f1.Haptics.Brake.HardBrakingEnabled = false;

        return new[] { general, gt3, ac, f1 };
    }
}
