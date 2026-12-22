namespace SimPedals.Core.GameController;

public enum ControllerStatus
{
    NotConnected,  // noch nicht versucht / getrennt
    NotInstalled,  // Treiber/DLL fehlt
    DeviceMissing, // Geraet nicht konfiguriert
    DeviceBusy,    // von einer anderen Anwendung belegt
    Error,
    Ready,
}

/// <summary>Achsen eines virtuellen Controllers (HID-Usage-Werte).</summary>
public enum ControllerAxis
{
    X = 0x30, Y = 0x31, Z = 0x32, Rx = 0x33, Ry = 0x34, Rz = 0x35, Slider0 = 0x36, Slider1 = 0x37,
}

/// <summary>Zuordnung Pedal -> Controllerachse und Geraetenummer (bei vJoy 1..16).</summary>
public sealed class ControllerMapping
{
    public int DeviceId { get; set; } = 1;
    public ControllerAxis Gas { get; set; } = ControllerAxis.X;
    public ControllerAxis Brake { get; set; } = ControllerAxis.Y;
    public ControllerAxis Clutch { get; set; } = ControllerAxis.Z;

    public ControllerMapping Clone() => (ControllerMapping)MemberwiseClone();

    public bool SameAs(ControllerMapping o) => DeviceId == o.DeviceId && Gas == o.Gas && Brake == o.Brake && Clutch == o.Clutch;

    /// <summary>Jede Achse darf nur einmal vergeben sein.</summary>
    public bool IsValid => DeviceId is >= 1 and <= 16 && Gas != Brake && Gas != Clutch && Brake != Clutch;
}

/// <summary>Achsenwerte 0..1. Clutch = null: Kupplung nicht angeschlossen, Achse wird nicht beschrieben.</summary>
public readonly record struct AxisFrame(double Gas, double Brake, double? Clutch);

/// <summary>
/// Austauschbares Backend fuer den virtuellen Gamecontroller. Neue Backends muessen nur diese Schnittstelle
/// implementieren und in <see cref="GameControllerFactory"/> registriert werden.
/// </summary>
public interface IGameController : IDisposable
{
    string BackendName { get; }
    ControllerStatus Status { get; }
    string StatusMessage { get; }

    /// <summary>Zuletzt geschriebene Werte (fuer Anzeige/Test).</summary>
    AxisFrame LastFrame { get; }

    bool Connect(ControllerMapping mapping);
    void Disconnect();

    /// <summary>Schreibt die Achsen. Darf nicht werfen; bei Problemen aendert sich <see cref="Status"/>.</summary>
    void Update(AxisFrame frame);
}

public sealed record BackendInfo(string Id, string DisplayName);

public static class GameControllerFactory
{
    public const string VJoy = "vjoy";
    public const string None = "none";

    public static IReadOnlyList<BackendInfo> Backends { get; } = new[]
    {
        new BackendInfo(VJoy, "vJoy"),
        new BackendInfo(None, "Keine Ausgabe (Simulation)"),
    };

    public static IGameController Create(string id) => id.ToLowerInvariant() switch
    {
        VJoy => new VJoyController(),
        _ => new NullController(),
    };
}

/// <summary>Backend ohne Ausgabe: Zum Testen der Oberflaeche und wenn kein Treiber installiert ist.</summary>
public sealed class NullController : IGameController
{
    public string BackendName => "Keine Ausgabe (Simulation)";
    public ControllerStatus Status { get; private set; } = ControllerStatus.NotConnected;
    public string StatusMessage { get; private set; } = "Nicht verbunden";
    public AxisFrame LastFrame { get; private set; }

    public bool Connect(ControllerMapping mapping)
    {
        Status = ControllerStatus.Ready;
        StatusMessage = "Simulation aktiv - es wird kein Controller ausgegeben.";
        return true;
    }

    public void Disconnect()
    {
        Status = ControllerStatus.NotConnected;
        StatusMessage = "Nicht verbunden";
    }

    public void Update(AxisFrame frame) => LastFrame = frame;

    public void Dispose() => Disconnect();
}
