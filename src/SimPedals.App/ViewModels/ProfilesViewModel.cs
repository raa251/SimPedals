using System.Collections.ObjectModel;
using System.Windows.Input;
using SimPedals.App.Services;
using SimPedals.Core.Localization;
using SimPedals.Core.Profiles;
using SimPedals.Core.Services;
using SimPedals.Core.Telemetry;

namespace SimPedals.App.ViewModels;

public sealed class ProfileItem : ObservableObject
{
    private bool _active;
    public ProfileItem(string name) => Name = name;
    public string Name { get; }
    public bool IsActive { get => _active; set => Set(ref _active, value); }
}

/// <summary>Profilverwaltung: aktivieren, anlegen, kopieren, umbenennen, loeschen, importieren, exportieren.</summary>
public sealed class ProfilesViewModel : PageViewModel
{
    private const string JsonFilter = "Profil (*.json)|*.json";

    private readonly AppCore _core;
    private readonly IAppServices _ui;
    private ProfileItem? _selected;
    private string _message = "";

    public ProfilesViewModel(AppCore core, IAppServices ui)
    {
        _core = core;
        _ui = ui;
        ActivateCommand = new RelayCommand(Activate, () => SelectedProfile != null);
        NewCommand = new RelayCommand(New);
        CopyCommand = new RelayCommand(Copy, () => SelectedProfile != null);
        RenameCommand = new RelayCommand(Rename, () => SelectedProfile != null);
        DeleteCommand = new RelayCommand(Delete, () => SelectedProfile != null);
        ImportCommand = new RelayCommand(Import);
        ExportCommand = new RelayCommand(Export, () => SelectedProfile != null);
        Reload();
    }

    public override string TitleKey => "nav.profiles";

    public ObservableCollection<ProfileItem> Items { get; } = new();
    public IReadOnlyList<GameKind> Games { get; } = Enum.GetValues<GameKind>();

    public ICommand ActivateCommand { get; }
    public ICommand NewCommand { get; }
    public ICommand CopyCommand { get; }
    public ICommand RenameCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand ImportCommand { get; }
    public ICommand ExportCommand { get; }

    public string Message { get => _message; private set => Set(ref _message, value); }

    public ProfileItem? SelectedProfile
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            Raise(nameof(SelectedGame));
            Raise(nameof(HasSelection));
            foreach (var c in new[] { ActivateCommand, CopyCommand, RenameCommand, DeleteCommand, ExportCommand })
                ((RelayCommand)c).RaiseCanExecuteChanged();
        }
    }

    public bool HasSelection => _selected != null;

    /// <summary>Spiel, bei dem das gewaehlte Profil automatisch aktiviert wird (pro Spiel nur ein Profil).</summary>
    public GameKind SelectedGame
    {
        get => _selected == null ? GameKind.None : _core.Profiles.Find(_selected.Name)?.AutoSelectGame ?? GameKind.None;
        set
        {
            if (_selected == null) return;
            var profile = _core.Profiles.Find(_selected.Name);
            if (profile == null) return;
            if (value != GameKind.None)
                foreach (var other in _core.Profiles.Profiles.Where(p => p != profile && p.AutoSelectGame == value))
                    other.AutoSelectGame = GameKind.None;
            profile.AutoSelectGame = value;
            _core.Profiles.SaveAll();
            Raise();
        }
    }

    public bool AutoSelect
    {
        get => _core.Settings.AutoSelectProfile;
        set
        {
            _core.Settings.AutoSelectProfile = value;
            _core.SaveSettings();
            Raise();
        }
    }

    public void Reload()
    {
        var keep = _selected?.Name ?? _core.Profiles.Active.Name;
        Items.Clear();
        foreach (var p in _core.Profiles.Profiles)
            Items.Add(new ProfileItem(p.Name) { IsActive = ReferenceEquals(p, _core.Profiles.Active) });
        SelectedProfile = Items.FirstOrDefault(i => string.Equals(i.Name, keep, StringComparison.OrdinalIgnoreCase)) ?? Items.FirstOrDefault();
    }

    public override void OnProfileChanged() => Reload();
    public override void OnShown() => Reload();

    private void Activate()
    {
        if (_selected == null) return;
        _core.Profiles.Activate(_selected.Name);
        Reload();
    }

    private void New()
    {
        var name = _ui.Prompt(Loc.Instance.T("prof.new"), Loc.Instance.T("prof.name"), "");
        if (string.IsNullOrWhiteSpace(name)) return;
        var p = _core.Profiles.Create(name);
        Reload();
        SelectedProfile = Items.FirstOrDefault(i => i.Name == p.Name);
    }

    private void Copy()
    {
        if (_selected == null) return;
        var name = _ui.Prompt(Loc.Instance.T("prof.copy"), Loc.Instance.T("prof.name"), _selected.Name + " " + Loc.Instance.T("prof.copySuffix"));
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            var p = _core.Profiles.Copy(_selected.Name, name);
            Reload();
            SelectedProfile = Items.FirstOrDefault(i => i.Name == p.Name);
        }
        catch (Exception ex) { Message = ex.Message; }
    }

    private void Rename()
    {
        if (_selected == null) return;
        var name = _ui.Prompt(Loc.Instance.T("prof.rename"), Loc.Instance.T("prof.name"), _selected.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!_core.Profiles.Rename(_selected.Name, name))
        {
            Message = Loc.Instance.T("prof.renameFailed");
            return;
        }
        var newName = name.Trim();
        if (_core.Profiles.Active.Name == newName) { _core.Settings.ActiveProfile = newName; _core.SaveSettings(); _core.RaiseProfileChanged(); }
        Message = "";
        Reload();
        SelectedProfile = Items.FirstOrDefault(i => i.Name == newName);
    }

    private void Delete()
    {
        if (_selected == null) return;
        if (!_ui.Confirm(Loc.Instance.T("prof.delete"), Loc.Instance.T("prof.deleteConfirm", _selected.Name))) return;
        Message = _core.Profiles.Delete(_selected.Name) ? "" : Loc.Instance.T("prof.deleteLast");
        Reload();
    }

    private void Import()
    {
        var path = _ui.PickOpenFile(JsonFilter);
        if (path == null) return;
        var p = _core.Profiles.Import(path, out var error);
        Message = p == null ? error ?? "" : Loc.Instance.T("prof.imported", p.Name);
        Reload();
    }

    private void Export()
    {
        if (_selected == null) return;
        _core.SaveActiveProfileNow();
        var path = _ui.PickSaveFile(JsonFilter, _selected.Name + ".json");
        if (path == null) return;
        try
        {
            _core.Profiles.Export(_selected.Name, path);
            Message = Loc.Instance.T("prof.exported");
        }
        catch (Exception ex) { Message = ex.Message; }
    }
}
