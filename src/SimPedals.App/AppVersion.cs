using System.Reflection;

namespace SimPedals.App;

/// <summary>Version der Anwendung, z. B. "1.1.0 (a1b2c3d)".</summary>
public static class AppVersion
{
    public static string Text { get; } = Read();

    private static string Read()
    {
        // Aufbau: "1.1.0+<Git-Commit>"; ohne Git fehlt der Teil nach dem Plus
        var full = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var parts = (full ?? "?").Split('+');
        return parts.Length > 1 && parts[1].Length >= 7 ? $"{parts[0]} ({parts[1][..7]})" : parts[0];
    }
}
