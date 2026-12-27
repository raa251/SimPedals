using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Input;
using SimPedals.App.Services;
using SimPedals.Core.Localization;
using SimPedals.Core.Scope;
using SimPedals.Core.Services;

namespace SimPedals.App.ViewModels;

/// <summary>Ein Signal in der Auswahlliste.</summary>
public sealed class ScopeSignalItem : ObservableObject
{
    private readonly Action _changed;
    private bool _isVisible;

    public ScopeSignalItem(ScopeSignalInfo info, bool visible, Action changed)
    {
        Info = info;
        _isVisible = visible;
        _changed = changed;
    }

    public ScopeSignalInfo Info { get; }
    public string Name => Loc.Instance.T(Info.NameKey);

    public bool IsVisible
    {
        get => _isVisible;
        set { if (Set(ref _isVisible, value)) _changed(); }
    }

    public void LanguageChanged() => Raise(nameof(Name));
}

public sealed class ScopeSignalGroup : ObservableObject
{
    public ScopeSignalGroup(ScopeGroup group, IReadOnlyList<ScopeSignalItem> items)
    {
        Group = group;
        Items = items;
    }

    public ScopeGroup Group { get; }
    public string Title => Loc.Instance.T("scope.group." + Group);
    public IReadOnlyList<ScopeSignalItem> Items { get; }

    public void LanguageChanged()
    {
        Raise(nameof(Title));
        foreach (var item in Items) item.LanguageChanged();
    }
}

public sealed record ScopeEventItem(ScopeEvent Event, string Text);

/// <summary>
/// Scope-Seite. Die Aufzeichnung selbst laeuft immer im Kern (<see cref="ScopeRecorder"/>); hier wird nur entschieden,
/// welcher Stand angezeigt wird: live oder eine festgehaltene Sicht.
/// </summary>
public sealed class ScopeViewModel : PageViewModel
{
    private readonly AppCore _core;
    private readonly IAppServices _ui;
    private bool _held;
    private string? _fileName;
    private ScopeEvent? _trigger;
    private IReadOnlyList<ScopeEventItem> _events = Array.Empty<ScopeEventItem>();
    private (int Count, double Last) _eventKey;
    private bool _bulkChange;

    public ScopeViewModel(AppCore core, IAppServices ui)
    {
        _core = core;
        _ui = ui;

        var saved = core.Settings.ScopeVisibleSignals;
        Groups = ScopeSignals.All
            .GroupBy(i => i.Group)
            .Select(g => new ScopeSignalGroup(g.Key, g.Select(i => new ScopeSignalItem(i,
                saved?.Contains(i.Signal.ToString()) ?? i.DefaultVisible, OnVisibilityChanged)).ToList()))
            .ToList();

        HoldCommand = new RelayCommand(() => Held = !Held);
        MarkerCommand = new RelayCommand(() => { _core.AddScopeMarker(); Invalidate(); });
        ZoomInCommand = new RelayCommand(() => ZoomCentered(0.5));
        ZoomOutCommand = new RelayCommand(() => ZoomCentered(2));
        WindowCommand = new RelayCommand(p => SetWindow(double.Parse((string)p!, CultureInfo.InvariantCulture)));
        ShowAllDataCommand = new RelayCommand(ShowAllData);
        ClearCommand = new RelayCommand(Clear);
        ExportCommand = new RelayCommand(() => Export(all: false));
        ExportAllCommand = new RelayCommand(() => Export(all: true));
        ImportCommand = new RelayCommand(Import);
        DefaultSignalsCommand = new RelayCommand(() => SelectSignals(i => i.DefaultVisible));
        AllSignalsCommand = new RelayCommand(() => SelectSignals(_ => true));
        NoSignalsCommand = new RelayCommand(() => SelectSignals(_ => false));
    }

    public override string TitleKey => "nav.scope";

    public IReadOnlyList<ScopeSignalGroup> Groups { get; }
    public IEnumerable<ScopeSignalItem> VisibleSignals => Groups.SelectMany(g => g.Items).Where(i => i.IsVisible);

    /// <summary>Gerade angezeigte Aufzeichnung.</summary>
    public ScopeData Data { get; private set; } = ScopeData.Empty;

    public ScopeViewport Viewport { get; } = new();

    // Messpunkte (Zeit auf der gemeinsamen Achse)
    public double? CursorTime { get; set; }
    public double? PointA { get; set; }
    public double? PointB { get; set; }

    /// <summary>Die Diagramme muessen neu gezeichnet werden.</summary>
    public event Action? Invalidated;

    public ICommand HoldCommand { get; }
    public ICommand MarkerCommand { get; }
    public ICommand ZoomInCommand { get; }
    public ICommand ZoomOutCommand { get; }
    public ICommand WindowCommand { get; }
    public ICommand ShowAllDataCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand ExportAllCommand { get; }
    public ICommand ImportCommand { get; }
    public ICommand DefaultSignalsCommand { get; }
    public ICommand AllSignalsCommand { get; }
    public ICommand NoSignalsCommand { get; }

    public bool Held
    {
        get => _held;
        set
        {
            if (_held == value) return;
            _held = value;
            if (!value)
            {
                _fileName = null;
                _trigger = null;
                _eventKey = default;
                PointA = PointB = null;
                if (TriggerArmed) _core.Scope.TriggerArmed = true; // fuer das naechste Ereignis wieder scharf
            }
            Update();
        }
    }

    private bool _triggerArmed;

    public bool TriggerArmed
    {
        get => _triggerArmed;
        set
        {
            if (!Set(ref _triggerArmed, value)) return;
            _core.Scope.TriggerArmed = value;
        }
    }

    public bool AutoScale
    {
        get => _core.Settings.ScopeAutoScale;
        set
        {
            _core.Settings.ScopeAutoScale = value;
            _core.SaveSettings();
            Raise();
            Invalidate();
        }
    }

    public IReadOnlyList<int> HistoryOptions { get; } = new[] { 5, 10, 30, 60 };

    public int HistoryMinutes
    {
        get => (int)_core.Settings.ScopeHistoryMinutes;
        set
        {
            _core.Settings.ScopeHistoryMinutes = value;
            _core.Scope.SetHistory(value);
            _core.SaveSettings();
            Raise();
        }
    }

    public double LaneHeight
    {
        get => Math.Clamp(_core.Settings.ScopeLaneHeight, 60, 300);
        set
        {
            _core.Settings.ScopeLaneHeight = value;
            Raise();
            Invalidate();
        }
    }

    public string HoldText => Loc.Instance.T(Held ? "scope.live" : "scope.hold");

    public string StateText
    {
        get
        {
            if (_fileName != null) return Loc.Instance.T("scope.stateFile", _fileName);
            if (_trigger != null) return Loc.Instance.T("scope.stateTrigger", Describe(_trigger));
            return Loc.Instance.T(Held ? "scope.stateHeld" : "scope.stateLive");
        }
    }

    /// <summary>Fensterbreite, Messpunkte und Delta.</summary>
    public string InfoText
    {
        get
        {
            var text = new StringBuilder(Loc.Instance.T("scope.window", Span(Viewport.Duration)));
            if (PointA is { } a) text.Append("   ·   A = ").Append(TimeText(a, 3));
            if (PointB is { } b) text.Append("   ·   B = ").Append(TimeText(b, 3));
            if (PointA is { } x && PointB is { } y)
            {
                var dt = Math.Abs(y - x);
                text.Append("   ·   Δt = ").Append(Span(dt));
                if (dt > 0) text.Append(CultureInfo.CurrentCulture, $"  ({1 / dt:0.##} Hz)");
            }
            text.Append("   ·   ").Append(Loc.Instance.T(Range.FromPoints ? "scope.statsAB" : "scope.statsVisible"));
            return text.ToString();
        }
    }

    /// <summary>Bereich fuer Statistik und Export: A bis B, sonst der sichtbare Ausschnitt.</summary>
    public (double From, double To, bool FromPoints) Range =>
        PointA is { } a && PointB is { } b
            ? (Math.Min(a, b), Math.Max(a, b), true)
            : (Viewport.Start, Viewport.End, false);

    public IReadOnlyList<ScopeEventItem> Events
    {
        get => _events;
        private set => Set(ref _events, value);
    }

    public ScopeEventItem? SelectedEvent
    {
        get => null;
        set
        {
            if (value == null) return;
            Held = true;
            Viewport.End = value.Event.Time + Viewport.Duration / 2;
            PointA = value.Event.Time;
            PointB = null;
            Invalidate();
            Raise();
        }
    }

    public string TimeText(double time, int decimals)
    {
        var format = decimals > 0 ? "." + new string('0', decimals) : "";
        // Geladene Dateien haben keine Uhrzeit, nur Sekunden
        return Data.StartUtc == DateTime.UnixEpoch
            ? time.ToString("0" + format, CultureInfo.CurrentCulture) + " s"
            : Data.StartUtc.AddSeconds(time).ToLocalTime().ToString("HH:mm:ss" + format, CultureInfo.InvariantCulture);
    }

    private static string Span(double seconds) =>
        seconds < 1 ? $"{seconds * 1000:0} ms" : seconds < 120 ? $"{seconds:0.##} s" : $"{seconds / 60:0.#} min";

    // ---- Aktualisierung --------------------------------------------------------------------------

    public override void Refresh(PedalSnapshot snapshot)
    {
        // Der Ausloeser haelt die Daten im Kern fest, auch wenn diese Seite nicht sichtbar war.
        // Eine von Hand angehaltene Ansicht wird nicht ueberschrieben.
        if (_core.Scope.TryTakeTriggered(out var captured, out var trigger) && !_held)
        {
            _held = true;
            _trigger = trigger;
            Data = captured;
            Viewport.End = Math.Min(captured.LastTime, trigger.Time + Viewport.Duration / 2);
            PointA = trigger.Time;
            PointB = null;
            _eventKey = default;
            Invalidate();
        }
        else if (!_held) Update();
    }

    public override void OnShown() => Update();

    public override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        foreach (var group in Groups) group.LanguageChanged();
        _eventKey = default;
        Invalidate();
    }

    private void Update()
    {
        if (!_held)
        {
            Data = _core.Scope.Capture();
            Viewport.End = Data.LastTime;
        }
        Invalidate();
    }

    /// <summary>Nach Aenderungen an Ausschnitt oder Messpunkten.</summary>
    public void Invalidate()
    {
        RefreshEvents();
        Raise(nameof(Held));
        Raise(nameof(HoldText));
        Raise(nameof(StateText));
        Raise(nameof(InfoText));
        Invalidated?.Invoke();
    }

    private void RefreshEvents()
    {
        var events = Data.Events;
        var key = (events.Count, events.Count > 0 ? events[^1].Time : 0);
        if (key == _eventKey) return;
        _eventKey = key;
        Events = events.Reverse().Take(200)
            .Select(e => new ScopeEventItem(e, TimeText(e.Time, 1) + "  " + Describe(e)))
            .ToList();
    }

    private static string Describe(ScopeEvent e)
    {
        var text = Loc.Instance.T("scope.event." + e.Kind);
        return e.Signal is { } s ? text + ": " + Loc.Instance.T(ScopeSignals.Info(s).NameKey) : text;
    }

    // ---- Zoom / Verschieben ----------------------------------------------------------------------

    /// <summary>Im Live-Betrieb bleibt der rechte Rand "jetzt", angehalten wird um den Ankerpunkt gezoomt.</summary>
    public void Zoom(double factor, double anchor)
    {
        if (Held)
        {
            Viewport.Zoom(factor, anchor);
            Viewport.Constrain(Data.FirstTime, Data.LastTime);
        }
        else Viewport.Duration *= factor;
        Invalidate();
    }

    public void Pan(double seconds)
    {
        Held = true;
        Viewport.Pan(seconds);
        Viewport.Constrain(Data.FirstTime, Data.LastTime);
        Invalidate();
    }

    private void ZoomCentered(double factor) => Zoom(factor, Viewport.Start + Viewport.Duration / 2);

    private void SetWindow(double seconds)
    {
        Viewport.Duration = seconds;
        if (Held) Viewport.Constrain(Data.FirstTime, Data.LastTime);
        Invalidate();
    }

    private void ShowAllData()
    {
        Viewport.Duration = Math.Max(1, Data.LastTime - Data.FirstTime);
        Viewport.End = Data.LastTime;
        Invalidate();
    }

    // ---- Auswahl, Loeschen, Dateien ----------------------------------------------------------------

    private void SelectSignals(Func<ScopeSignalInfo, bool> visible)
    {
        _bulkChange = true;
        foreach (var item in Groups.SelectMany(g => g.Items)) item.IsVisible = visible(item.Info);
        _bulkChange = false;
        OnVisibilityChanged();
    }

    private void OnVisibilityChanged()
    {
        if (_bulkChange) return;
        _core.Settings.ScopeVisibleSignals = VisibleSignals.Select(i => i.Info.Signal.ToString()).ToList();
        _core.SaveSettings();
        Invalidate();
    }

    private static string CsvFilter => Loc.Instance.T("scope.csvName") + " (*.csv)|*.csv";

    private void Clear()
    {
        if (!_ui.Confirm(Title, Loc.Instance.T("scope.clearConfirm"))) return;
        _core.Scope.Clear();
        _held = false;
        _fileName = null;
        _trigger = null;
        PointA = PointB = null;
        _eventKey = (-1, 0);
        if (TriggerArmed) _core.Scope.TriggerArmed = true;
        Update();
    }

    private async void Export(bool all)
    {
        var data = Data;
        var (from, to, _) = all ? (data.FirstTime, data.LastTime, false) : Range;
        var path = _ui.PickSaveFile(CsvFilter, $"simpedals-scope-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        if (path == null) return;
        try
        {
            // ScopeData ist unveraenderlich, das Schreiben darf im Hintergrund laufen
            await Task.Run(() =>
            {
                using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
                ScopeCsv.Write(writer, data, from, to);
            });
        }
        catch (Exception ex)
        {
            _core.Log.Error("Scope-Export fehlgeschlagen", ex);
            _ui.ShowMessage(Title, Loc.Instance.T("scope.fileError", ex.Message));
        }
    }

    private void Import()
    {
        var path = _ui.PickOpenFile(CsvFilter);
        if (path == null) return;
        try
        {
            using var reader = new StreamReader(path);
            var data = ScopeCsv.Read(reader);
            _held = true;
            _trigger = null;
            _fileName = Path.GetFileName(path);
            Data = data;
            PointA = PointB = null;
            _eventKey = (-1, 0);
            ShowAllData();
        }
        catch (Exception ex)
        {
            _core.Log.Error("Scope-Import fehlgeschlagen", ex);
            _ui.ShowMessage(Title, Loc.Instance.T("scope.fileError", ex.Message));
        }
    }
}
