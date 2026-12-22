using System.Text;

namespace SimPedals.Core.Logging;

public enum LogLevel { Debug, Info, Warn, Error }

public sealed record LogEntry(DateTime Time, LogLevel Level, string Message);

/// <summary>Einfache Logging-Schnittstelle (threadsicher in allen Implementierungen).</summary>
public interface ILog
{
    void Write(LogLevel level, string message, Exception? ex = null);

    void Debug(string message) => Write(LogLevel.Debug, message);
    void Info(string message) => Write(LogLevel.Info, message);
    void Warn(string message, Exception? ex = null) => Write(LogLevel.Warn, message, ex);
    void Error(string message, Exception? ex = null) => Write(LogLevel.Error, message, ex);
}

public sealed class NullLog : ILog
{
    public static readonly NullLog Instance = new();
    public void Write(LogLevel level, string message, Exception? ex = null) { }
}

/// <summary>
/// Schreibt Logzeilen in Tagesdateien und haelt die letzten Eintraege fuer die Oberflaeche im Speicher.
/// Fehler beim Schreiben werden verschluckt - Logging darf die Anwendung nie stoeren.
/// </summary>
public sealed class FileLog : ILog
{
    private readonly object _lock = new();
    private readonly Queue<LogEntry> _recent = new();
    private readonly int _memoryLines;

    public string Directory { get; }

    public event Action<LogEntry>? EntryAdded;

    public FileLog(string directory, int memoryLines = 500, int keepDays = 14)
    {
        Directory = directory;
        _memoryLines = memoryLines;
        try
        {
            System.IO.Directory.CreateDirectory(directory);
            Prune(keepDays);
        }
        catch
        {
            // Logging darf nicht zum Absturz fuehren
        }
    }

    public IReadOnlyList<LogEntry> Recent
    {
        get { lock (_lock) return _recent.ToArray(); }
    }

    public void Write(LogLevel level, string message, Exception? ex = null)
    {
        var now = DateTime.Now;
        var text = ex == null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}";
        var entry = new LogEntry(now, level, text);

        lock (_lock)
        {
            _recent.Enqueue(entry);
            while (_recent.Count > _memoryLines) _recent.Dequeue();

            try
            {
                var path = Path.Combine(Directory, $"simpedals-{now:yyyyMMdd}.log");
                var sb = new StringBuilder();
                sb.Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(" [").Append(level.ToString().ToUpperInvariant()).Append("] ").Append(text);
                if (ex != null && level >= LogLevel.Error) sb.AppendLine().Append(ex);
                sb.AppendLine();
                File.AppendAllText(path, sb.ToString());
            }
            catch
            {
                // ignorieren
            }
        }

        try { EntryAdded?.Invoke(entry); } catch { /* Abonnenten duerfen nicht stoeren */ }
    }

    private void Prune(int keepDays)
    {
        foreach (var file in System.IO.Directory.GetFiles(Directory, "simpedals-*.log"))
        {
            try
            {
                if (File.GetLastWriteTime(file) < DateTime.Now.AddDays(-keepDays)) File.Delete(file);
            }
            catch
            {
                // ignorieren
            }
        }
    }
}
