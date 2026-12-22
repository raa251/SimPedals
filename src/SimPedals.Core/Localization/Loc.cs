using System.ComponentModel;
using System.Globalization;

namespace SimPedals.Core.Localization;

/// <summary>
/// Einfache Zweisprachigkeit (de/en). Die Texte stehen in <see cref="LocTable"/> im Format "schluessel | deutsch | english".
/// Fehlt ein Schluessel, wird der Schluessel selbst angezeigt (sichtbarer Hinweis statt Absturz).
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    private Dictionary<string, (string De, string En)> _table = Parse(LocTable.Raw);
    private bool _english;

    public static Loc Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Language => _english ? "en" : "de";

    /// <summary>Indexer fuer WPF-Bindings: <c>{Binding [key], Source=...}</c>.</summary>
    public string this[string key] => T(key);

    public void SetLanguage(string? language)
    {
        var english = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        if (english == _english) return;
        _english = english;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
    }

    public string T(string key) =>
        _table.TryGetValue(key, out var v) ? (_english && v.En.Length > 0 ? v.En : v.De) : key;

    public string T(string key, params object?[] args)
    {
        try { return string.Format(CultureInfo.CurrentCulture, T(key), args); }
        catch (FormatException) { return T(key); }
    }

    public bool Contains(string key) => _table.ContainsKey(key);

    public IEnumerable<string> Keys => _table.Keys;

    /// <summary>Nur fuer Tests: ersetzt die Tabelle.</summary>
    internal void Replace(string raw) => _table = Parse(raw);

    private static Dictionary<string, (string, string)> Parse(string raw)
    {
        var map = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        foreach (var line in raw.Split('\n'))
        {
            var l = line.Trim();
            if (l.Length == 0 || l.StartsWith('#')) continue;
            var parts = l.Split('|');
            if (parts.Length < 2) continue;
            var key = parts[0].Trim();
            var de = parts[1].Trim();
            var en = parts.Length > 2 ? parts[2].Trim() : de;
            if (key.Length > 0) map[key] = (de, en);
        }
        return map;
    }
}
