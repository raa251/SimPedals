namespace SimPedals.Core.Telemetry;

public enum GameKind { None, AssettoCorsaCompetizione, AssettoCorsa }

public enum TelemetryState
{
    NoGame,        // Kein Spiel verbunden
    GameDetected,  // Spiel erkannt (noch keine/keine Live-Daten)
    Receiving,     // Telemetrie wird empfangen
    Stale,         // Telemetrie veraltet
    Error,         // Telemetriefehler
}

/// <summary>
/// Gemeinsames Telemetrie-Modell. Jedes Feld ist nullable: <c>null</c> bedeutet "vom Spiel/Adapter nicht
/// geliefert". Effekte duerfen nur aus tatsaechlich vorhandenen Werten entstehen.
/// </summary>
public sealed record TelemetryData
{
    public GameKind Game { get; init; }
    public DateTime TimestampUtc { get; init; }

    /// <summary>false in Menue/Pause/Replay (nur ACC meldet das). Standard: live.</summary>
    public bool IsLive { get; init; } = true;

    public bool? AbsActive { get; init; }
    /// <summary>0..1; null, wenn das Spiel nur ein Ein/Aus-Signal liefert.</summary>
    public double? AbsStrength { get; init; }
    public bool? TcActive { get; init; }
    public double? TcStrength { get; init; }

    public double? SpeedKmh { get; init; }
    public double? Gas { get; init; }
    public double? Brake { get; init; }
    public double? Clutch { get; init; }

    /// <summary>Rohwert des Spiels (ACC/AC: 0 = Rueckwaerts, 1 = Neutral, 2 = 1. Gang). Nur Aenderungen werden ausgewertet.</summary>
    public int? Gear { get; init; }

    /// <summary>Hoechster Bremsdruck der vier Raeder, wie vom Spiel gemeldet (nur ACC).</summary>
    public double? BrakePressure { get; init; }

    /// <summary>Hoechster Radschlupf-Wert der vier Raeder, wie vom Spiel gemeldet (nur ACC, Bedeutung unverifiziert).</summary>
    public double? WheelSlip { get; init; }
}

public sealed record TelemetrySnapshot(
    TelemetryState State,
    GameKind Game,
    string Message,
    TelemetryData? Data,
    DateTime? LastPacketUtc)
{
    public static readonly TelemetrySnapshot NoGame = new(TelemetryState.NoGame, GameKind.None, "", null, null);
}

/// <summary>Ergebnis eines Adapter-Abrufs.</summary>
public sealed record PollResult(TelemetryData? Data, bool IsNew, string? Error = null, string? Message = null)
{
    public static PollResult Waiting(string? message = null) => new(null, false, null, message);
    public static PollResult Failed(string error) => new(null, false, error, null);
}

/// <summary>Ein Spiel-Adapter. Alle Methoden werden vom Telemetrie-Thread sequentiell aufgerufen.</summary>
public interface ITelemetryAdapter : IDisposable
{
    GameKind Game { get; }
    string Name { get; }

    /// <summary>Laeuft das Spiel (Prozess)? Wird hoechstens einmal pro Sekunde abgefragt.</summary>
    bool IsGameRunning();

    void Start();
    void Stop();

    PollResult Poll();
}
