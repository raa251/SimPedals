using System.Text.Json;
using System.Text.Json.Serialization;
using SimPedals.Core.GameController;

namespace SimPedals.Core.Settings;

public sealed class AppSettings
{
    /// <summary>"auto" oder ein fester Port wie "COM5".</summary>
    public string PortName { get; set; } = "auto";
    public int BaudRate { get; set; } = 115200;
    public bool AutoConnect { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }

    /// <summary>Beim Schliessen des Fensters im Systemtray weiterlaufen.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>"de" oder "en".</summary>
    public string Language { get; set; } = "de";
    public bool DarkTheme { get; set; } = true;

    /// <summary>Abfragerate der Spieltelemetrie (Hz).</summary>
    public double TelemetryHz { get; set; } = 60;

    public string ControllerBackend { get; set; } = GameControllerFactory.VJoy;

    /// <summary>Aktualisierungsrate der Controllerausgabe (Hz).</summary>
    public int ControllerRateHz { get; set; } = 100;

    public string ActiveProfile { get; set; } = "Allgemeines Pedalprofil";
    public bool AutoSelectProfile { get; set; }

    /// <summary>Beim Verbinden die PC-Konfiguration an den ESP32 senden.</summary>
    public bool SyncConfigOnConnect { get; set; } = true;

    // ---- Scope-Ansicht ----
    /// <summary>Laenge der Aufzeichnung im Speicher (Minuten, 0.1..60).</summary>
    public double ScopeHistoryMinutes { get; set; } = 10;

    /// <summary>Eingeblendete Signale (Namen); null = Standardauswahl.</summary>
    public List<string>? ScopeVisibleSignals { get; set; }
    public double ScopeLaneHeight { get; set; } = 110;
    public bool ScopeAutoScale { get; set; } = true;
}

/// <summary>Datenordner: %APPDATA%\SimPedals (ueberschreibbar fuer Tests).</summary>
public sealed class AppPaths
{
    public AppPaths(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimPedals");
        ProfilesDirectory = Path.Combine(Root, "profiles");
        LogDirectory = Path.Combine(Root, "logs");
        SettingsFile = Path.Combine(Root, "settings.json");
        StatisticsFile = Path.Combine(Root, "statistics.json");
    }

    public string Root { get; }
    public string ProfilesDirectory { get; }
    public string LogDirectory { get; }
    public string SettingsFile { get; }
    public string StatisticsFile { get; }
}

/// <summary>JSON-Dateien lesen/schreiben. Beschaedigte Dateien werden gesichert statt zum Absturz zu fuehren.</summary>
public static class JsonStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static T LoadOrDefault<T>(string path, Func<T> create, Action<string>? onProblem = null) where T : class
    {
        try
        {
            if (!File.Exists(path)) return create();
            var json = File.ReadAllText(path);
            var value = JsonSerializer.Deserialize<T>(json, Options);
            return value ?? create();
        }
        catch (Exception ex)
        {
            onProblem?.Invoke($"{Path.GetFileName(path)} ist beschaedigt ({ex.Message}); Standardwerte werden verwendet.");
            try { File.Move(path, path + ".bad", overwrite: true); } catch { /* ignorieren */ }
            return create();
        }
    }

    /// <summary>Atomar schreiben (temporaere Datei + Austausch).</summary>
    public static void Save<T>(string path, T value)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        File.Move(tmp, path, overwrite: true);
    }
}
