using System.Globalization;
using System.Windows.Input;
using SimPedals.Core.Calibration;
using SimPedals.Core.Localization;
using SimPedals.Core.Models;
using SimPedals.Core.Services;
using SimPedals.App.Services;

namespace SimPedals.App.ViewModels;

/// <summary>
/// Bearbeitung der Kalibrierung eines Pedals. Aenderungen gehen direkt ins aktive Profil,
/// werden aber nur uebernommen, wenn die Kalibrierung danach gueltig ist (sonst Fehlertext, keine Aenderung).
/// </summary>
public sealed class PedalEditorViewModel : ObservableObject
{
    private readonly AppCore _core;
    private readonly PedalKind _kind;
    private readonly Func<PedalCalibration> _get;
    private readonly Action<PedalCalibration> _set;

    private CalibrationSession? _session;
    private string? _error;
    private string _wizardMessage = "";
    private double _wizardProgress;
    private bool _curveEnabled;
    private double _curve1 = 25, _curve2 = 50, _curve3 = 75;
    private (double X, double Y)[] _curvePoints = Array.Empty<(double, double)>();
    private double _markerX, _markerY;
    private bool _showMarker;
    private string _liveText = "–";
    private double _livePercent;
    private bool _available;
    private int _lastRaw;
    private bool _hasRaw;

    public PedalEditorViewModel(AppCore core, PedalKind kind, string titleKey,
        Func<PedalCalibration> get, Action<PedalCalibration> set)
    {
        _core = core;
        _kind = kind;
        _get = get;
        _set = set;
        TitleKey = titleKey;

        StartWizardCommand = new RelayCommand(StartWizard);
        CaptureCommand = new RelayCommand(Capture, () => _session is { Step: CalibrationStep.ReleasePedal or CalibrationStep.PressPedal });
        CancelWizardCommand = new RelayCommand(CancelWizard, () => _session != null && _session.Step != CalibrationStep.Idle);
        ApplyWizardCommand = new RelayCommand(ApplyWizard, () => _session is { Step: CalibrationStep.Review });
        SetMinFromLiveCommand = new RelayCommand(() => { if (_hasRaw) RawMin = _lastRaw; }, () => _hasRaw);
        SetMaxFromLiveCommand = new RelayCommand(() => { if (_hasRaw) RawMax = _lastRaw; }, () => _hasRaw);
        ResetCommand = new RelayCommand(Reset);

        Reload();
    }

    public string TitleKey { get; }
    public string Title => Loc.Instance.T(TitleKey);
    public PedalKind Kind => _kind;

    public ICommand StartWizardCommand { get; }
    public ICommand CaptureCommand { get; }
    public ICommand CancelWizardCommand { get; }
    public ICommand ApplyWizardCommand { get; }
    public ICommand SetMinFromLiveCommand { get; }
    public ICommand SetMaxFromLiveCommand { get; }
    public ICommand ResetCommand { get; }

    private PedalCalibration Cal => _get();

    // ---- Werte --------------------------------------------------------------------------------------

    public double RawMin { get => Cal.RawMin; set => Edit(c => c.RawMin = Math.Round(value)); }
    public double RawMax { get => Cal.RawMax; set => Edit(c => c.RawMax = Math.Round(value)); }
    public double DeadzoneStartPct { get => Math.Round(Cal.DeadzoneStart * 100, 1); set => Edit(c => c.DeadzoneStart = value / 100); }
    public double DeadzoneEndPct { get => Math.Round(Cal.DeadzoneEnd * 100, 1); set => Edit(c => c.DeadzoneEnd = value / 100); }
    public double SaturationPct { get => Math.Round(Cal.Saturation * 100, 1); set => Edit(c => c.Saturation = value / 100); }
    public double Sensitivity { get => Math.Round(Cal.Sensitivity, 2); set => Edit(c => c.Sensitivity = value); }
    public bool Invert { get => Cal.Invert; set => Edit(c => c.Invert = value); }

    public bool CurveEnabled
    {
        get => _curveEnabled;
        set
        {
            if (_curveEnabled == value) return;
            if (Edit(c => c.Curve = value ? BuildCurve() : Array.Empty<CurvePoint>())) _curveEnabled = value;
            Raise();
        }
    }

    public double Curve1 { get => _curve1; set { _curve1 = value; CurveEdited(); Raise(); } }
    public double Curve2 { get => _curve2; set { _curve2 = value; CurveEdited(); Raise(); } }
    public double Curve3 { get => _curve3; set { _curve3 = value; CurveEdited(); Raise(); } }

    private void CurveEdited()
    {
        if (_curveEnabled) Edit(c => c.Curve = BuildCurve());
    }

    private CurvePoint[] BuildCurve() => new[]
    {
        new CurvePoint(0.25, Math.Clamp(_curve1 / 100, 0, 1)),
        new CurvePoint(0.50, Math.Clamp(_curve2 / 100, 0, 1)),
        new CurvePoint(0.75, Math.Clamp(_curve3 / 100, 0, 1)),
    };

    // ---- Anzeige ------------------------------------------------------------------------------------

    public string? Error { get => _error; private set { if (Set(ref _error, value)) Raise(nameof(HasError)); } }
    public bool HasError => !string.IsNullOrEmpty(_error);

    public IReadOnlyList<(double X, double Y)> CurvePoints => _curvePoints;
    public double MarkerX { get => _markerX; private set => Set(ref _markerX, value); }
    public double MarkerY { get => _markerY; private set => Set(ref _markerY, value); }
    public bool ShowMarker { get => _showMarker; private set => Set(ref _showMarker, value); }
    public string LiveText { get => _liveText; private set => Set(ref _liveText, value); }
    public double LivePercent { get => _livePercent; private set => Set(ref _livePercent, value); }
    public bool Available { get => _available; private set => Set(ref _available, value); }

    public bool WizardActive => _session is { Step: not CalibrationStep.Idle };
    public string WizardMessage { get => _wizardMessage; private set => Set(ref _wizardMessage, value); }
    public double WizardProgress { get => _wizardProgress; private set => Set(ref _wizardProgress, value); }

    // ---- Aktionen -----------------------------------------------------------------------------------

    /// <summary>Liest alle Werte neu aus dem Profil (Profilwechsel, Laden vom ESP32, Reset).</summary>
    public void Reload()
    {
        var c = Cal;
        _curveEnabled = c.Curve.Length > 0;
        if (_curveEnabled)
        {
            _curve1 = Math.Round(PedalProcessor.ApplyCurve(c.Curve, 0.25) * 100, 1);
            _curve2 = Math.Round(PedalProcessor.ApplyCurve(c.Curve, 0.50) * 100, 1);
            _curve3 = Math.Round(PedalProcessor.ApplyCurve(c.Curve, 0.75) * 100, 1);
        }
        else
        {
            _curve1 = 25; _curve2 = 50; _curve3 = 75;
        }
        Error = null;
        RefreshCurve();
        Raise(string.Empty);
    }

    public void LanguageChanged()
    {
        Raise(nameof(Title));
        UpdateWizardText();
    }

    private bool Edit(Action<PedalCalibration> change)
    {
        var candidate = Cal.Clone();
        change(candidate);
        var errors = candidate.Validate();
        if (errors.Count > 0)
        {
            Error = errors[0];
            Raise(string.Empty); // Anzeige springt auf den gueltigen Wert zurueck
            return false;
        }

        var target = Cal;
        target.RawMin = candidate.RawMin;
        target.RawMax = candidate.RawMax;
        target.DeadzoneStart = candidate.DeadzoneStart;
        target.DeadzoneEnd = candidate.DeadzoneEnd;
        target.Saturation = candidate.Saturation;
        target.Invert = candidate.Invert;
        target.Sensitivity = candidate.Sensitivity;
        target.Curve = candidate.Curve;

        Error = null;
        _core.NotifyProfileEdited();
        RefreshCurve();
        Raise(string.Empty);
        return true;
    }

    private void RefreshCurve()
    {
        _curvePoints = PedalProcessor.SampleCurve(Cal);
        Raise(nameof(CurvePoints));
    }

    private void Reset()
    {
        var fresh = _kind == PedalKind.Brake
            ? new PedalCalibration { RawMin = 0, RawMax = 100000, DeadzoneStart = 0.01 }
            : new PedalCalibration();
        _set(fresh);
        _core.NotifyProfileEdited();
        CancelWizard();
        Reload();
    }

    // ---- Assistent ----------------------------------------------------------------------------------

    private void StartWizard()
    {
        _session = new CalibrationSession(_kind, 30, 60);
        _session.Start();
        AfterWizardChange();
    }

    private void Capture()
    {
        _session?.Advance();
        AfterWizardChange();
    }

    private void CancelWizard()
    {
        _session?.Cancel();
        _session = null;
        AfterWizardChange();
    }

    private void ApplyWizard()
    {
        if (_session is not { Step: CalibrationStep.Review } s) return;
        var candidate = Cal.Clone();
        if (!s.TryApply(candidate, out var error))
        {
            Error = error;
            return;
        }
        if (Edit(c => { c.RawMin = candidate.RawMin; c.RawMax = candidate.RawMax; }))
        {
            _session = null;
            AfterWizardChange();
        }
    }

    private void AfterWizardChange()
    {
        UpdateWizardText();
        Raise(nameof(WizardActive));
        foreach (var cmd in new[] { CaptureCommand, CancelWizardCommand, ApplyWizardCommand })
            ((RelayCommand)cmd).RaiseCanExecuteChanged();
    }

    private void UpdateWizardText()
    {
        var step = _session?.Step ?? CalibrationStep.Idle;
        var key = step switch
        {
            CalibrationStep.ReleasePedal => "cal.step.release",
            CalibrationStep.CapturingMin => "cal.step.capMin",
            CalibrationStep.PressPedal => "cal.step.press",
            CalibrationStep.CapturingMax => "cal.step.capMax",
            CalibrationStep.Review => "cal.step.review",
            _ => "cal.step.idle",
        };
        var text = Loc.Instance.T(key);
        if (step == CalibrationStep.Review && _session is { MinRaw: { } mn, MaxRaw: { } mx })
            text += " " + Loc.Instance.T("cal.step.result", mn.ToString("0", CultureInfo.CurrentCulture), mx.ToString("0", CultureInfo.CurrentCulture));
        WizardMessage = text;
    }

    // ---- 30-Hz-Aktualisierung -----------------------------------------------------------------------

    public void Refresh(PedalSnapshot s)
    {
        var (live, raw, percent) = _kind switch
        {
            PedalKind.Gas => (s.HasPedalData, s.GasRaw, s.GasPercent),
            PedalKind.Brake => (s.HasPedalData && s.Hx711Ready, s.BrakeRaw, s.BrakePercent),
            _ => (s.HasPedalData && s.ClutchPresent, s.ClutchRaw, s.ClutchPercent),
        };

        Available = live;
        _hasRaw = live;
        _lastRaw = raw;
        LiveText = live ? raw.ToString(CultureInfo.CurrentCulture) : "–";
        LivePercent = live ? percent : 0;
        ((RelayCommand)SetMinFromLiveCommand).RaiseCanExecuteChanged();
        ((RelayCommand)SetMaxFromLiveCommand).RaiseCanExecuteChanged();

        // Marker auf der Kennlinie: Eingang = Pedalweg, Ausgang = Ergebnis
        var c = Cal;
        var span = c.RawMax - c.RawMin;
        if (live && Math.Abs(span) >= PedalCalibration.MinSpan)
        {
            var x = PedalProcessor.Clamp01((raw - c.RawMin) / span);
            MarkerX = c.Invert ? 1 - x : x;
            MarkerY = percent / 100;
            ShowMarker = true;
        }
        else
        {
            ShowMarker = false;
        }

        if (_session != null && live)
        {
            _session.Feed(raw);
            if (_session.Step != CalibrationStep.Idle)
            {
                WizardProgress = _session.Progress;
                UpdateWizardText();
                foreach (var cmd in new[] { CaptureCommand, ApplyWizardCommand })
                    ((RelayCommand)cmd).RaiseCanExecuteChanged();
            }
        }
        else if (_session != null && !live && _session.Step is CalibrationStep.CapturingMin or CalibrationStep.CapturingMax)
        {
            // Daten fehlen waehrend der Erfassung: Hinweis statt stillem Stillstand
            WizardMessage = Loc.Instance.T("cal.step.noData");
        }
    }
}

/// <summary>Kalibrierungsseite: drei Pedale, Bremse-Tara/Loadcell, ESP32-Abgleich.</summary>
public sealed class CalibrationViewModel : PageViewModel
{
    private const int RawHistory = 15;

    private readonly AppCore _core;
    private readonly IAppServices _ui;
    private readonly Queue<int> _brakeRaws = new();
    private double? _unloaded, _loaded;
    private double _knownKg = 10;
    private string _loadcellMessage = "";
    private string _syncMessage = "";
    private bool _busy;

    public CalibrationViewModel(AppCore core, IAppServices ui)
    {
        _core = core;
        _ui = ui;

        Gas = new PedalEditorViewModel(core, PedalKind.Gas, "gauge.gas", () => core.Profiles.Active.Gas, c => core.Profiles.Active.Gas = c);
        Brake = new PedalEditorViewModel(core, PedalKind.Brake, "gauge.brake", () => core.Profiles.Active.Brake, c => core.Profiles.Active.Brake = c);
        Clutch = new PedalEditorViewModel(core, PedalKind.Clutch, "gauge.clutch", () => core.Profiles.Active.Clutch, c => core.Profiles.Active.Clutch = c);
        Pedals = new[] { Gas, Brake, Clutch };

        TareCommand = new RelayCommand(Tare);
        CaptureUnloadedCommand = new RelayCommand(() => { _unloaded = AverageBrakeRaw(); Raise(nameof(UnloadedText)); LoadcellMessage = ""; }, () => _brakeRaws.Count > 0);
        CaptureLoadedCommand = new RelayCommand(() => { _loaded = AverageBrakeRaw(); Raise(nameof(LoadedText)); LoadcellMessage = ""; }, () => _brakeRaws.Count > 0);
        ComputeCountsCommand = new RelayCommand(ComputeCounts);
        SendCommand = new RelayCommand(Send);
        LoadCommand = new RelayCommand(async () => await LoadFromDeviceAsync(), () => !_busy);
        SaveCommand = new RelayCommand(() => { _core.SaveActiveProfileNow(); SyncMessage = Loc.Instance.T("cal.saved"); });
    }

    public override string TitleKey => "nav.calibration";

    public PedalEditorViewModel Gas { get; }
    public PedalEditorViewModel Brake { get; }
    public PedalEditorViewModel Clutch { get; }
    public IReadOnlyList<PedalEditorViewModel> Pedals { get; }

    public ICommand TareCommand { get; }
    public ICommand CaptureUnloadedCommand { get; }
    public ICommand CaptureLoadedCommand { get; }
    public ICommand ComputeCountsCommand { get; }
    public ICommand SendCommand { get; }
    public ICommand LoadCommand { get; }
    public ICommand SaveCommand { get; }

    public bool ClutchEnabled
    {
        get => _core.Profiles.Active.ClutchEnabled;
        set
        {
            if (_core.Profiles.Active.ClutchEnabled == value) return;
            _core.Profiles.Active.ClutchEnabled = value;
            _core.NotifyProfileEdited();
            Raise();
        }
    }

    public double KnownKg
    {
        get => _knownKg;
        set { if (Set(ref _knownKg, value)) LoadcellMessage = ""; }
    }

    public double CountsPerKg
    {
        get => _core.Profiles.Active.LoadcellCountsPerKg;
        set
        {
            if (!double.IsFinite(value) || value <= 0)
            {
                LoadcellMessage = Loc.Instance.T("cal.lc.invalid");
                Raise();
                return;
            }
            _core.Profiles.Active.LoadcellCountsPerKg = value;
            _core.Profiles.Active.LoadcellCalibrated = true;
            _core.NotifyProfileEdited();
            Raise();
        }
    }

    public string UnloadedText => _unloaded?.ToString("0", CultureInfo.CurrentCulture) ?? "–";
    public string LoadedText => _loaded?.ToString("0", CultureInfo.CurrentCulture) ?? "–";
    public string LoadcellMessage { get => _loadcellMessage; private set => Set(ref _loadcellMessage, value); }
    public string SyncMessage { get => _syncMessage; private set => Set(ref _syncMessage, value); }

    private double AverageBrakeRaw() => _brakeRaws.Count == 0 ? 0 : _brakeRaws.Average();

    private void Tare()
    {
        LoadcellMessage = Loc.Instance.T(_core.Device.Tare() ? "cal.lc.tareSent" : "cal.lc.tareFailed");
    }

    private void ComputeCounts()
    {
        if (_unloaded is null || _loaded is null)
        {
            LoadcellMessage = Loc.Instance.T("cal.lc.needBoth");
            return;
        }
        if (!LoadcellCalibration.TryComputeCountsPerKg(_unloaded.Value, _loaded.Value, _knownKg, out var counts, out var error))
        {
            LoadcellMessage = error ?? Loc.Instance.T("cal.lc.invalid");
            return;
        }
        CountsPerKg = counts;
        LoadcellMessage = Loc.Instance.T("cal.lc.result", counts.ToString("0.0", CultureInfo.CurrentCulture));
    }

    private void Send()
    {
        SyncMessage = Loc.Instance.T(_core.SendConfigToDevice() ? "cal.sent" : "cal.sendFailed");
    }

    private async Task LoadFromDeviceAsync()
    {
        _busy = true;
        ((RelayCommand)LoadCommand).RaiseCanExecuteChanged();
        try
        {
            var (ok, message) = await _core.LoadConfigFromDeviceAsync();
            SyncMessage = ok ? Loc.Instance.T("cal.loaded") : message;
        }
        catch (Exception ex)
        {
            _core.Log.Error("Konfiguration laden fehlgeschlagen", ex);
            SyncMessage = ex.Message;
        }
        finally
        {
            _busy = false;
            ((RelayCommand)LoadCommand).RaiseCanExecuteChanged();
        }
    }

    public override void Refresh(PedalSnapshot s)
    {
        if (s.HasPedalData)
        {
            _brakeRaws.Enqueue(s.BrakeRaw);
            while (_brakeRaws.Count > RawHistory) _brakeRaws.Dequeue();
        }
        else
        {
            _brakeRaws.Clear();
        }
        ((RelayCommand)CaptureUnloadedCommand).RaiseCanExecuteChanged();
        ((RelayCommand)CaptureLoadedCommand).RaiseCanExecuteChanged();

        foreach (var p in Pedals) p.Refresh(s);
    }

    public override void OnProfileChanged()
    {
        foreach (var p in Pedals) p.Reload();
        Raise(nameof(ClutchEnabled));
        Raise(nameof(CountsPerKg));
    }

    public override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        foreach (var p in Pedals) p.LanguageChanged();
    }
}
