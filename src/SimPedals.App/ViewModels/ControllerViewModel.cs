using System.Globalization;
using System.Windows.Input;
using SimPedals.App.Services;
using SimPedals.Core.GameController;
using SimPedals.Core.Localization;
using SimPedals.Core.Services;

namespace SimPedals.App.ViewModels;

/// <summary>Controller-Seite: Zuordnung, Achsentest, Rueckmeldung von Windows ("sieht Windows die Achsen?").</summary>
public sealed class ControllerViewModel : PageViewModel
{
    private readonly AppCore _core;
    private readonly IAppServices _ui;
    private readonly StatusChip _backend = new("chip.controller");
    private string _message = "";
    private string _mappingError = "";
    private bool _testActive;
    private bool _sweep;
    private double _testGas, _testBrake, _testClutch;
    private double _sweepStart = double.NaN;
    private int _probeCounter;
    private string _probeText = "";
    private string _probeName = "";
    private StatusLevel _probeLevel = StatusLevel.Idle;
    private string _outGas = "–", _outBrake = "–", _outClutch = "–";
    private string[] _readAxes = { "–", "–", "–", "–", "–", "–" };

    public ControllerViewModel(AppCore core, IAppServices ui)
    {
        _core = core;
        _ui = ui;
        ReconnectCommand = new RelayCommand(() => _core.ReconnectController());
        OpenPanelCommand = new RelayCommand(() => _ui.OpenGameControllerPanel());
        ProbeNowCommand = new RelayCommand(Probe);
    }

    public override string TitleKey => "nav.controller";

    public IReadOnlyList<ControllerAxis> Axes { get; } = Enum.GetValues<ControllerAxis>();
    public IReadOnlyList<int> DeviceIds { get; } = Enumerable.Range(1, 16).ToArray();
    public IReadOnlyList<BackendInfo> Backends => GameControllerFactory.Backends;

    public ICommand ReconnectCommand { get; }
    public ICommand OpenPanelCommand { get; }
    public ICommand ProbeNowCommand { get; }

    public StatusChip Backend => _backend;
    public string Message { get => _message; private set => Set(ref _message, value); }
    public string MappingError { get => _mappingError; private set { if (Set(ref _mappingError, value)) Raise(nameof(HasMappingError)); } }
    public bool HasMappingError => _mappingError.Length > 0;

    // ---- Zuordnung ----------------------------------------------------------------------------------

    private ControllerMapping Map => _core.Profiles.Active.Mapping;

    public int DeviceId { get => Map.DeviceId; set => ChangeMapping(m => m.DeviceId = value); }
    public ControllerAxis GasAxis { get => Map.Gas; set => ChangeMapping(m => m.Gas = value); }
    public ControllerAxis BrakeAxis { get => Map.Brake; set => ChangeMapping(m => m.Brake = value); }
    public ControllerAxis ClutchAxis { get => Map.Clutch; set => ChangeMapping(m => m.Clutch = value); }

    private void ChangeMapping(Action<ControllerMapping> change)
    {
        var candidate = Map.Clone();
        change(candidate);
        if (!candidate.IsValid)
        {
            MappingError = Loc.Instance.T("ctl.mapInvalid");
            Raise(string.Empty); // Auswahl springt zurueck
            return;
        }
        var m = Map;
        m.DeviceId = candidate.DeviceId;
        m.Gas = candidate.Gas;
        m.Brake = candidate.Brake;
        m.Clutch = candidate.Clutch;
        MappingError = "";
        _core.NotifyProfileEdited(controllerChanged: true);
        Raise(string.Empty);
    }

    // ---- Achsentest ---------------------------------------------------------------------------------

    public bool TestActive
    {
        get => _testActive;
        set
        {
            if (!Set(ref _testActive, value)) return;
            if (!value) { _sweep = false; Raise(nameof(Sweep)); _core.SetAxisTest(null); }
        }
    }

    public bool Sweep
    {
        get => _sweep;
        set
        {
            if (!Set(ref _sweep, value)) return;
            _sweepStart = double.NaN;
            if (value) TestActive = true;
        }
    }

    public double TestGas { get => _testGas; set => Set(ref _testGas, value); }
    public double TestBrake { get => _testBrake; set => Set(ref _testBrake, value); }
    public double TestClutch { get => _testClutch; set => Set(ref _testClutch, value); }

    // ---- Anzeige ------------------------------------------------------------------------------------

    public string OutGas { get => _outGas; private set => Set(ref _outGas, value); }
    public string OutBrake { get => _outBrake; private set => Set(ref _outBrake, value); }
    public string OutClutch { get => _outClutch; private set => Set(ref _outClutch, value); }

    public string ProbeText { get => _probeText; private set => Set(ref _probeText, value); }
    public string ProbeName { get => _probeName; private set => Set(ref _probeName, value); }
    public StatusLevel ProbeLevel { get => _probeLevel; private set => Set(ref _probeLevel, value); }
    public string ReadX => _readAxes[0];
    public string ReadY => _readAxes[1];
    public string ReadZ => _readAxes[2];
    public string ReadR => _readAxes[3];
    public string ReadU => _readAxes[4];
    public string ReadV => _readAxes[5];

    private void Probe()
    {
        var r = JoystickProbe.Read(_core.Settings.ControllerBackend == GameControllerFactory.VJoy ? "vJoy" : "");
        ProbeLevel = r.Found ? StatusLevel.Ok : StatusLevel.Warn;
        ProbeText = r.Found ? Loc.Instance.T("ctl.probe.ok") : Loc.Instance.T("ctl.probe.none");
        ProbeName = r.Found ? r.DeviceName : r.Message;
        _readAxes = r.Axes.Select(a => a is { } v ? (v * 100).ToString("0", CultureInfo.CurrentCulture) + " %" : "–").ToArray();
        Raise(nameof(ReadX)); Raise(nameof(ReadY)); Raise(nameof(ReadZ));
        Raise(nameof(ReadR)); Raise(nameof(ReadU)); Raise(nameof(ReadV));
    }

    public override void Refresh(PedalSnapshot s)
    {
        _backend.Update(StatusFormatter.Controller(s));
        Message = s.ControllerMessage;

        var f = s.ControllerFrame;
        OutGas = Pct(f.Gas);
        OutBrake = Pct(f.Brake);
        OutClutch = f.Clutch is { } c ? Pct(c) : Loc.Instance.T("ctl.notWritten");

        if (_testActive)
        {
            double gas = _testGas / 100, brake = _testBrake / 100, clutch = _testClutch / 100;
            if (_sweep)
            {
                var now = Environment.TickCount64 / 1000.0;
                if (double.IsNaN(_sweepStart)) _sweepStart = now;
                // Dreieckwelle 4 s, die Achsen sind um je 1/3 Periode versetzt
                gas = Tri((now - _sweepStart) / 4);
                brake = Tri((now - _sweepStart) / 4 + 1.0 / 3);
                clutch = Tri((now - _sweepStart) / 4 + 2.0 / 3);
                TestGas = gas * 100; TestBrake = brake * 100; TestClutch = clutch * 100;
            }
            // erneuert den 3-s-Ablauf des Tests in jedem Durchlauf
            _core.SetAxisTest(new AxisFrame(gas, brake, clutch));
        }

        // Windows-Rueckmeldung ca. 5x pro Sekunde
        if (++_probeCounter >= 6)
        {
            _probeCounter = 0;
            Probe();
        }
    }

    private static double Tri(double phase)
    {
        var p = phase - Math.Floor(phase);
        return p < 0.5 ? p * 2 : 2 - p * 2;
    }

    private static string Pct(double v) => (v * 100).ToString("0", CultureInfo.CurrentCulture) + " %";

    public override void OnHidden()
    {
        // Test endet beim Verlassen der Seite
        TestActive = false;
    }

    public override void OnProfileChanged() => Raise(string.Empty);

    public override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        _backend.LanguageChanged();
    }
}
