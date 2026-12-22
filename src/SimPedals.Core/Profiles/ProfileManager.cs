using SimPedals.Core.Logging;
using SimPedals.Core.Settings;
using SimPedals.Core.Telemetry;

namespace SimPedals.Core.Profiles;

/// <summary>Profile erstellen, umbenennen, kopieren, loeschen, importieren, exportieren und speichern.</summary>
public sealed class ProfileManager
{
    private readonly string _directory;
    private readonly ILog _log;
    private readonly object _lock = new();
    private readonly List<Profile> _profiles = new();
    private volatile Profile _active;
    private volatile bool _dirty;

    public ProfileManager(string directory, ILog? log = null)
    {
        _directory = directory;
        _log = log ?? NullLog.Instance;
        _active = new Profile();
    }

    /// <summary>Aktives Profil (wird live bearbeitet; nie null).</summary>
    public Profile Active => _active;

    public IReadOnlyList<Profile> Profiles
    {
        get { lock (_lock) return _profiles.ToArray(); }
    }

    /// <summary>Aenderungen am aktiven Profil, die noch nicht gespeichert sind.</summary>
    public bool IsDirty => _dirty;

    public event Action? ListChanged;
    public event Action<Profile>? ActiveChanged;

    public void MarkDirty() => _dirty = true;

    public void Load(string? preferredActive)
    {
        lock (_lock)
        {
            _profiles.Clear();
            if (Directory.Exists(_directory))
            {
                foreach (var file in Directory.GetFiles(_directory, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    var p = JsonStore.LoadOrDefault<Profile>(file, () => null!, m => _log.Warn(m));
                    if (p != null && !string.IsNullOrWhiteSpace(p.Name) && !_profiles.Any(x => SameName(x.Name, p.Name)))
                        _profiles.Add(p);
                }
            }

            if (_profiles.Count == 0)
            {
                foreach (var p in Profile.CreateDefaults())
                {
                    _profiles.Add(p);
                    SaveFile(p);
                }
            }
        }

        _active = Find(preferredActive) ?? _profiles[0];
        _dirty = false;
        ListChanged?.Invoke();
        ActiveChanged?.Invoke(_active);
    }

    public Profile? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        lock (_lock) return _profiles.FirstOrDefault(p => SameName(p.Name, name));
    }

    public bool Activate(string name)
    {
        var p = Find(name);
        if (p == null) return false;
        if (ReferenceEquals(p, _active)) return true;
        SaveActiveIfDirty();
        _active = p;
        _dirty = false;
        _log.Info($"Profil aktiviert: {p.Name}");
        ActiveChanged?.Invoke(p);
        return true;
    }

    /// <summary>Erstes Profil, das fuer das erkannte Spiel hinterlegt ist.</summary>
    public Profile? FindForGame(GameKind game)
    {
        if (game == GameKind.None) return null;
        lock (_lock) return _profiles.FirstOrDefault(p => p.AutoSelectGame == game);
    }

    public Profile Create(string name)
    {
        name = MakeUnique(name);
        var p = new Profile { Name = name };
        Add(p);
        return p;
    }

    public Profile Copy(string sourceName, string? newName = null)
    {
        var source = Find(sourceName) ?? throw new InvalidOperationException("Profil nicht gefunden.");
        var copy = source.Clone(MakeUnique(newName ?? source.Name + " Kopie"));
        copy.AutoSelectGame = GameKind.None; // nur ein Profil pro Spiel automatisch
        Add(copy);
        return copy;
    }

    public bool Rename(string oldName, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0) return false;
        var p = Find(oldName);
        if (p == null) return false;
        if (!SameName(oldName, newName) && Find(newName) != null) return false;

        lock (_lock)
        {
            DeleteFile(p);
            p.Name = newName;
            SaveFile(p);
        }
        ListChanged?.Invoke();
        return true;
    }

    public bool Delete(string name)
    {
        var p = Find(name);
        if (p == null) return false;
        lock (_lock)
        {
            if (_profiles.Count <= 1) return false; // mindestens ein Profil bleibt
            _profiles.Remove(p);
            DeleteFile(p);
        }

        if (ReferenceEquals(p, _active))
        {
            _active = Profiles[0];
            _dirty = false;
            ActiveChanged?.Invoke(_active);
        }
        ListChanged?.Invoke();
        return true;
    }

    public void Export(string name, string path)
    {
        var p = Find(name) ?? throw new InvalidOperationException("Profil nicht gefunden.");
        JsonStore.Save(path, p);
    }

    /// <summary>Importiert ein Profil. Ungueltige Dateien ergeben einen Fehlertext statt einer Ausnahme.</summary>
    public Profile? Import(string path, out string? error)
    {
        error = null;
        try
        {
            var text = File.ReadAllText(path);
            var p = System.Text.Json.JsonSerializer.Deserialize<Profile>(text, JsonStore.Options);
            if (p == null || string.IsNullOrWhiteSpace(p.Name)) { error = "Die Datei enthaelt kein gueltiges Profil."; return null; }

            var problems = p.ValidationErrors();
            if (problems.Count > 0) { error = "Das Profil enthaelt ungueltige Werte: " + string.Join(" ", problems); return null; }

            p.Name = MakeUnique(p.Name);
            Add(p);
            return p;
        }
        catch (Exception ex)
        {
            error = "Import fehlgeschlagen: " + ex.Message;
            return null;
        }
    }

    public void SaveActiveIfDirty()
    {
        if (!_dirty) return;
        _dirty = false;
        try
        {
            lock (_lock) SaveFile(_active);
        }
        catch (Exception ex)
        {
            _dirty = true;
            _log.Error("Profil konnte nicht gespeichert werden", ex);
        }
    }

    public void SaveAll()
    {
        lock (_lock)
        {
            foreach (var p in _profiles)
            {
                try { SaveFile(p); }
                catch (Exception ex) { _log.Error($"Profil {p.Name} konnte nicht gespeichert werden", ex); }
            }
        }
        _dirty = false;
    }

    public void NotifyListChanged() => ListChanged?.Invoke();

    // ---- intern ------------------------------------------------------------------------------------

    private void Add(Profile p)
    {
        lock (_lock)
        {
            _profiles.Add(p);
            SaveFile(p);
        }
        ListChanged?.Invoke();
    }

    private string MakeUnique(string name)
    {
        name = string.IsNullOrWhiteSpace(name) ? "Neues Profil" : name.Trim();
        if (Find(name) == null) return name;
        for (var i = 2; ; i++)
        {
            var candidate = $"{name} {i}";
            if (Find(candidate) == null) return candidate;
        }
    }

    private static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private string FilePath(Profile p) => Path.Combine(_directory, SanitizeFileName(p.Name) + ".json");

    private void SaveFile(Profile p) => JsonStore.Save(FilePath(p), p);

    private void DeleteFile(Profile p)
    {
        try
        {
            var path = FilePath(p);
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            _log.Warn("Profildatei konnte nicht geloescht werden", ex);
        }
    }

    public static string SanitizeFileName(string name)
    {
        // Windows-Regeln immer anwenden, damit Profildateien zwischen Systemen austauschbar bleiben
        var invalid = Path.GetInvalidFileNameChars().Concat("\\/:*?\"<>|").ToHashSet();
        var chars = name.Trim().Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
        var s = new string(chars).Trim('.', ' ');
        return s.Length == 0 ? "Profil" : s;
    }
}
