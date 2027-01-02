using System.Diagnostics;
using System.Runtime.InteropServices;
using SimPedals.Core.GameController;
using SimPedals.Core.Haptics;
using SimPedals.Core.Logging;
using SimPedals.Core.Models;
using SimPedals.Core.Calibration;
using SimPedals.Core.Profiles;
using SimPedals.Core.Scope;
using SimPedals.Core.SerialCommunication;
using SimPedals.Core.Settings;
using SimPedals.Core.Statistics;
using SimPedals.Core.Telemetry;

namespace SimPedals.Core.Services;

/// <summary>Hinweis fuer das Dashboard. Key = Lokalisierungsschluessel, Arg = optionaler Zusatztext.</summary>
public sealed record Notice(string Key, bool Critical, string? Arg = null);

/// <summary>Unveraenderlicher Zustand fuer die Oberflaeche (wird mit ~100 Hz neu erzeugt, die UI liest mit ~30 Hz).</summary>
public sealed record PedalSnapshot
{
    public ConnectionState Connection { get; init; }
    public string? Port { get; init; }
    public double DataRateHz { get; init; }
    public string? Firmware { get; init; }

    /// <summary>true, wenn aktuelle Pedaldaten vorliegen.</summary>
    public bool HasPedalData { get; init; }

    public int GasRaw { get; init; }
    public double GasPercent { get; init; }
    public int BrakeRaw { get; init; }
    public double BrakeKg { get; init; }
    public bool LoadcellCalibrated { get; init; }
    public double BrakePercent { get; init; }
    public bool Hx711Ready { get; init; }
    public bool Hx711Slow { get; init; }
    public int ClutchRaw { get; init; }
    public bool ClutchPresent { get; init; }
    public double ClutchPercent { get; init; }

    public ControllerStatus ControllerStatus { get; init; }
    public string ControllerMessage { get; init; } = "";
    public string ControllerBackend { get; init; } = "";
    public bool AxisTestActive { get; init; }
    public AxisFrame ControllerFrame { get; init; }

    public string ActiveProfile { get; init; } = "";
    public TelemetrySnapshot Telemetry { get; init; } = TelemetrySnapshot.NoGame;

    public MotorOutput MotorBrake { get; init; }
    public MotorOutput MotorGas { get; init; }
    public MotorOutput MotorClutch { get; init; }

    public IReadOnlyList<Notice> Notices { get; init; } = Array.Empty<Notice>();
    public long ParseErrors { get; init; }
}

/// <summary>
/// Zentrale Verdrahtung: ESP32-Verbindung, Kalibrierung, Controllerausgabe, Motoren, Telemetrie, Profile, Einstellungen.
/// Die Echtzeitschleife laeuft auf einem eigenen Thread; die Oberflaeche liest nur <see cref="Snapshot"/>.
/// </summary>
public sealed class AppCore : IDisposable
{
    private readonly Func<string, IGameController> _controllerFactory;
    private readonly SynchronizationContext? _ui;
    private readonly AxisFilter _fGas = new(), _fBrake = new(), _fClutch = new();
    private readonly object _controllerLock = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private IGameController _controller;
    private string _controllerBackendId = "";
    private ControllerMapping _controllerMapping = new();
    private double _lastControllerTry = double.NegativeInfinity;
    private string _lastControllerMessage = "";

    private Thread? _outputThread;
    private volatile bool _running;
    private Timer? _autosave;
    private double _statsSavedAt;
    private bool _timerPeriodSet;

    private volatile PedalSnapshot _snapshot = new();
    private IReadOnlyList<Notice> _notices = Array.Empty<Notice>();
    private double _noticesAt = double.NegativeInfinity;

    private sealed record AxisTest(AxisFrame Frame, long UntilTicks);
    private volatile AxisTest? _axisTest;

    private TaskCompletionSource<DeviceConfig>? _configWaiter;

    private readonly float[] _sample = new float[ScopeSignals.Count];
    private DeviceTelemetry? _lastPacket;
    private float _packetInterval = float.NaN;
    private float _linesPerRead = float.NaN;
    private float _deviceInterval = float.NaN;

    public AppCore(
        AppPaths? paths = null,
        ISerialTransportFactory? serialFactory = null,
        IEnumerable<ITelemetryAdapter>? adapters = null,
        Func<string, IGameController>? controllerFactory = null,
        ILog? log = null,
        SynchronizationContext? uiContext = null)
    {
        Paths = paths ?? new AppPaths();
        FileLog = log as FileLog ?? (log == null ? new FileLog(Paths.LogDirectory) : null);
        Log = log ?? FileLog!;
        _ui = uiContext ?? SynchronizationContext.Current;
        _controllerFactory = controllerFactory ?? GameControllerFactory.Create;

        Settings = new AppSettings();
        Profiles = new ProfileManager(Paths.ProfilesDirectory, Log);
        Device = new DeviceConnection(serialFactory ?? new SerialPortTransportFactory(), Log);
        Telemetry = new TelemetryManager(adapters ?? new ITelemetryAdapter[] { new AccSharedMemoryAdapter(), new AcUdpAdapter() }, Log);
        Haptics = new HapticEngine();
        _controller = new NullController();
    }

    public AppPaths Paths { get; }
    public ILog Log { get; }
    public FileLog? FileLog { get; }
    public AppSettings Settings { get; private set; }
    public ProfileManager Profiles { get; }
    public DeviceConnection Device { get; }
    public TelemetryManager Telemetry { get; }
    public HapticEngine Haptics { get; }

    public IGameController Controller
    {
        get { lock (_controllerLock) return _controller; }
    }

    public PedalSnapshot Snapshot => _snapshot;

    /// <summary>Dauerhafte Signalaufzeichnung fuer die Scope-Ansicht (laeuft unabhaengig von der Oberflaeche).</summary>
    public ScopeRecorder Scope { get; } = new();

    /// <summary>Betriebsstundenzaehler und Statistik (zaehlt, solange das Programm laeuft).</summary>
    public UsageTracker Statistics { get; } = new();

    /// <summary>Setzt eine Markierung zum aktuellen Zeitpunkt in die Aufzeichnung.</summary>
    public void AddScopeMarker() => Scope.AddMarker(_clock.Elapsed.TotalSeconds);

    /// <summary>Werte oder Auswahl des aktiven Profils haben sich geaendert (auf dem UI-Thread, falls beim Erzeugen vorhanden).</summary>
    public event Action? ProfileChanged;

    // ---- Start / Stop ------------------------------------------------------------------------------

    public void Start()
    {
        if (_running) return;

        try { Directory.CreateDirectory(Paths.Root); } catch (Exception ex) { Log.Error("Datenordner nicht anlegbar", ex); }
        Log.Info("SimPedals startet");

        Settings = JsonStore.LoadOrDefault(Paths.SettingsFile, () => new AppSettings(), m => Log.Warn(m));
        Localization.Loc.Instance.SetLanguage(Settings.Language);

        Profiles.ActiveChanged += OnActiveProfileChanged;
        Profiles.Load(Settings.ActiveProfile);

        Statistics.Load(Paths.StatisticsFile, m => Log.Warn(m));
        Scope.SetHistory(Settings.ScopeHistoryMinutes);
        ApplyDeviceOptions();
        Device.SessionStarted += OnSessionStarted;
        Device.ConfigReceived += OnConfigReceived;

        Telemetry.Changed += OnTelemetryChanged;
        ApplyTelemetrySettings();
        Telemetry.Start();

        EnsureController(0, force: true);

        _running = true;
        if (OperatingSystem.IsWindows()) _timerPeriodSet = TimeBeginPeriod(1) == 0;
        _outputThread = new Thread(OutputLoop) { Name = "SimPedals-Output", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _outputThread.Start();
        _autosave = new Timer(_ => Autosave(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));

        Device.Start();
    }

    public void Dispose()
    {
        if (!_running && _outputThread == null) return;
        _running = false;
        _autosave?.Dispose();
        _outputThread?.Join(1000);
        _outputThread = null;

        try { Controller.Update(new AxisFrame(0, 0, null)); } catch { /* ignorieren */ }

        Device.SetMotors(0, 0, 0);
        Device.Stop();
        Telemetry.Dispose();

        lock (_controllerLock)
        {
            try { _controller.Dispose(); } catch { /* ignorieren */ }
        }

        Profiles.SaveActiveIfDirty();
        SaveSettings();
        SaveStatistics();
        if (_timerPeriodSet && OperatingSystem.IsWindows()) TimeEndPeriod(1);
        Log.Info("SimPedals beendet");
    }

    // ---- Statistik ---------------------------------------------------------------------------------

    private void Autosave()
    {
        Profiles.SaveActiveIfDirty();
        // Statistik alle 30 s: bei einem Absturz fehlt hoechstens diese Zeit
        if (_clock.Elapsed.TotalSeconds - _statsSavedAt >= 30) SaveStatistics();
    }

    public void SaveStatistics()
    {
        _statsSavedAt = _clock.Elapsed.TotalSeconds;
        try { Statistics.Save(Paths.StatisticsFile); }
        catch (Exception ex) { Log.Error("Statistik konnte nicht gespeichert werden", ex); }
    }

    // ---- Einstellungen -----------------------------------------------------------------------------

    public void SaveSettings()
    {
        try { JsonStore.Save(Paths.SettingsFile, Settings); }
        catch (Exception ex) { Log.Error("Einstellungen konnten nicht gespeichert werden", ex); }
    }

    /// <summary>Uebernimmt geaenderte <see cref="Settings"/> (Port, Baudrate, Telemetrie, Controller, Sprache) und speichert sie.</summary>
    public void ApplySettings()
    {
        Localization.Loc.Instance.SetLanguage(Settings.Language);
        var portChanged = ApplyDeviceOptions();
        ApplyTelemetrySettings();
        EnsureController(0, force: true);
        SaveSettings();
        if (portChanged) Device.Reconnect();
    }

    private bool ApplyDeviceOptions()
    {
        var o = Device.Options;
        var changed = !string.Equals(o.PortName, Settings.PortName, StringComparison.OrdinalIgnoreCase) || o.BaudRate != Settings.BaudRate;
        o.PortName = string.IsNullOrWhiteSpace(Settings.PortName) ? "auto" : Settings.PortName;
        o.BaudRate = Settings.BaudRate;
        o.AutoConnect = Settings.AutoConnect;
        return changed;
    }

    private void ApplyTelemetrySettings()
    {
        var p = Profiles.Active.Telemetry;
        Telemetry.Enabled = p.Enabled;
        Telemetry.PollHz = Math.Clamp(Settings.TelemetryHz, 5, 200);
        Telemetry.StaleAfter = TimeSpan.FromSeconds(Math.Clamp(p.StaleSeconds, 0.2, 10));
    }

    // ---- Profile -----------------------------------------------------------------------------------

    private void OnActiveProfileChanged(Profile profile)
    {
        Settings.ActiveProfile = profile.Name;
        SaveSettings();
        ApplyTelemetrySettings();
        EnsureController(0, force: false);
        _fGas.Reset();
        _fBrake.Reset();
        _fClutch.Reset();
        if (Settings.SyncConfigOnConnect) SendConfigToDevice();
        RaiseProfileChanged();
    }

    /// <summary>Nach Aenderungen am aktiven Profil aufrufen (markiert als ungespeichert, uebernimmt Telemetrie-/Controllereinstellungen).</summary>
    public void NotifyProfileEdited(bool controllerChanged = false, bool telemetryChanged = false)
    {
        Profiles.MarkDirty();
        if (telemetryChanged) ApplyTelemetrySettings();
        if (controllerChanged) EnsureController(0, force: false);
    }

    /// <summary>Sofort speichern (Schaltflaeche "Speichern").</summary>
    public void SaveActiveProfileNow()
    {
        Profiles.MarkDirty();
        Profiles.SaveActiveIfDirty();
    }

    public void RaiseProfileChanged()
    {
        var handler = ProfileChanged;
        if (handler == null) return;
        if (_ui != null) _ui.Post(_ => handler(), null);
        else handler();
    }

    private void OnTelemetryChanged(TelemetrySnapshot snapshot)
    {
        if (!Settings.AutoSelectProfile || snapshot.Game == GameKind.None) return;
        if (snapshot.State is TelemetryState.NoGame) return;

        var target = Profiles.FindForGame(snapshot.Game);
        if (target != null && !ReferenceEquals(target, Profiles.Active))
        {
            Log.Info($"Automatische Profilwahl: {target.Name}");
            Profiles.Activate(target.Name);
        }
    }

    // ---- ESP32-Konfiguration -----------------------------------------------------------------------

    public DeviceConfig BuildDeviceConfig()
    {
        var p = Profiles.Active;
        return DeviceConfig.FromCalibrations(p.Gas, p.Clutch, p.Brake, p.LoadcellCountsPerKg);
    }

    public bool SendConfigToDevice()
    {
        var errors = Profiles.Active.ValidationErrors();
        if (errors.Count > 0)
        {
            Log.Warn("Konfiguration nicht an ESP32 gesendet: " + string.Join(" ", errors));
            return false;
        }
        return Device.SendConfig(BuildDeviceConfig());
    }

    /// <summary>Fordert die Konfiguration vom ESP32 an und uebernimmt sie ins aktive Profil.</summary>
    public async Task<(bool Ok, string Message)> LoadConfigFromDeviceAsync()
    {
        if (!Device.IsConnected) return (false, "ESP32 nicht verbunden.");

        var tcs = new TaskCompletionSource<DeviceConfig>(TaskCreationOptions.RunContinuationsAsynchronously);
        _configWaiter = tcs;
        if (!Device.RequestConfig()) return (false, "Anfrage konnte nicht gesendet werden.");

        var finished = await Task.WhenAny(tcs.Task, Task.Delay(2000)).ConfigureAwait(false);
        _configWaiter = null;
        if (finished != tcs.Task) return (false, "Keine Antwort vom ESP32 (Zeitueberschreitung).");

        var cfg = await tcs.Task.ConfigureAwait(false);
        var p = Profiles.Active;
        if (!cfg.TryApplyTo(p.Gas, p.Clutch, p.Brake, out var counts, out var errors))
            return (false, "Die Konfiguration des ESP32 ist ungueltig: " + string.Join(" ", errors));

        p.LoadcellCountsPerKg = counts;
        Profiles.MarkDirty();
        RaiseProfileChanged();
        return (true, "");
    }

    private void OnConfigReceived(DeviceConfig cfg) => _configWaiter?.TrySetResult(cfg);

    private void OnSessionStarted()
    {
        if (Settings.SyncConfigOnConnect) SendConfigToDevice();
    }

    // ---- Achsentest --------------------------------------------------------------------------------

    /// <summary>Ueberschreibt die Controllerachsen (Testfenster). <c>null</c> beendet den Test. Laeuft nach 3 s ohne Erneuerung ab.</summary>
    public void SetAxisTest(AxisFrame? frame)
    {
        _axisTest = frame == null ? null : new AxisTest(frame.Value, Stopwatch.GetTimestamp() + 3 * Stopwatch.Frequency);
    }

    // ---- Motortest ---------------------------------------------------------------------------------

    /// <summary>Startet einen Motortest (unabhaengig vom Spiel). Wirkt nur bei verbundenem ESP32 und eingeschaltetem Hauptschalter.</summary>
    public void TestMotor(MotorId motor, double seconds = 1.5) =>
        Haptics.StartTest(motor, _clock.Elapsed.TotalSeconds, seconds);

    public bool IsMotorTesting(MotorId motor) => Haptics.IsTesting(motor, _clock.Elapsed.TotalSeconds);

    // ---- Controller --------------------------------------------------------------------------------

    /// <summary>Controller-Backend sofort neu verbinden (z. B. nach vJoy-Installation oder Konfiguration).</summary>
    public void ReconnectController() => EnsureController(0, force: true);

    private void EnsureController(double nowSeconds, bool force)
    {
        lock (_controllerLock)
        {
            var id = Settings.ControllerBackend;
            var mapping = Profiles.Active.Mapping;
            var changed = id != _controllerBackendId || !mapping.SameAs(_controllerMapping);

            if (!force && !changed && _controller.Status == ControllerStatus.Ready) return;
            if (!force && !changed && nowSeconds - _lastControllerTry < 2.0) return;

            _lastControllerTry = nowSeconds;
            if (id != _controllerBackendId)
            {
                try { _controller.Dispose(); } catch { /* ignorieren */ }
                _controller = _controllerFactory(id);
                _controllerBackendId = id;
            }

            _controllerMapping = mapping.Clone();
            var ok = _controller.Connect(_controllerMapping);
            if (_controller.StatusMessage != _lastControllerMessage)
            {
                _lastControllerMessage = _controller.StatusMessage;
                if (ok) Log.Info($"Gamecontroller: {_controller.StatusMessage}");
                else Log.Warn($"Gamecontroller: {_controller.StatusMessage}");
            }
        }
    }

    // ---- Echtzeitschleife --------------------------------------------------------------------------

    private void OutputLoop()
    {
        var sw = _clock;
        var last = sw.Elapsed.TotalSeconds;
        var next = last;

        while (_running)
        {
            var interval = 1.0 / Math.Clamp(Settings.ControllerRateHz, 30, 500);
            var now = sw.Elapsed.TotalSeconds;

            try
            {
                OutputTick(now, now - last);
            }
            catch (Exception ex)
            {
                Log.Error("Fehler in der Echtzeitschleife", ex);
                Thread.Sleep(50);
            }
            last = now;

            next += interval;
            var wait = next - sw.Elapsed.TotalSeconds;
            if (wait < -0.1) next = sw.Elapsed.TotalSeconds; // zu weit zurueck: neu synchronisieren
            else if (wait > 0.0015) Thread.Sleep(1);
            else if (wait > 0) Thread.SpinWait(200);
        }
    }

    private void OutputTick(double now, double dt)
    {
        var profile = Profiles.Active;
        var device = Device.LatestTelemetry;
        var fresh = device != null && Device.TelemetryAge < TimeSpan.FromMilliseconds(500);

        double gas = 0, brake = 0;
        double? clutch = null;
        var brakeValid = false;

        if (fresh && device != null)
        {
            gas = PedalProcessor.Apply(profile.Gas, device.GasRaw);

            brakeValid = device.Hx711Ready;
            if (brakeValid) brake = PedalProcessor.Apply(profile.Brake, device.BrakeRaw);

            if (device.ClutchPresent && profile.ClutchEnabled) clutch = PedalProcessor.Apply(profile.Clutch, device.ClutchRaw);
        }

        var gasCalibrated = gas;
        var brakeCalibrated = brake;
        var clutchCalibrated = clutch;

        Configure(_fGas, profile.Filter);
        Configure(_fBrake, profile.Filter);
        Configure(_fClutch, profile.Filter);
        gas = _fGas.Process(gas);
        brake = _fBrake.Process(brake);
        if (clutch != null) clutch = _fClutch.Process(clutch.Value);
        else _fClutch.Reset();

        // Testfenster ueberschreibt die Pedale, laeuft aber automatisch ab
        var frame = new AxisFrame(gas, brake, clutch);
        var test = _axisTest;
        var testActive = false;
        if (test != null)
        {
            if (Stopwatch.GetTimestamp() < test.UntilTicks) { frame = test.Frame; testActive = true; }
            else _axisTest = null;
        }

        EnsureController(now, force: false);
        IGameController controller;
        lock (_controllerLock) controller = _controller;
        controller.Update(frame);

        // Motoren (Pedalpositionen aus der Kalibrierung, nie aus dem Testfenster)
        var tel = Telemetry.Current;
        var hin = new HapticInput(
            DeviceConnected: Device.IsConnected && fresh,
            BrakePedal: brakeValid ? brake : null,
            GasPedal: fresh ? gas : null,
            ClutchPedal: clutch,
            Telemetry: tel,
            NowSeconds: now);
        var motors = Haptics.Compute(profile.Haptics, hin);
        Device.SetMotors(motors.Brake.Value, motors.Gas.Value, motors.Clutch.Value);

        Statistics.Add(new UsageSample(
            dt, Device.IsConnected, fresh,
            fresh ? gasCalibrated : null,
            brakeValid ? brakeCalibrated : null,
            clutchCalibrated,
            brakeValid && profile.LoadcellCalibrated ? device?.BrakeKg : null,
            motors.Brake.Value, motors.Gas.Value, motors.Clutch.Value,
            tel.State == TelemetryState.Receiving && tel.Data is { IsLive: true },
            tel.Data?.AbsActive == true,
            tel.Data?.TcActive == true,
            tel.Data?.Gear));

        Record(now, device, fresh, brakeValid, gasCalibrated, brakeCalibrated, clutchCalibrated, frame, motors, tel);

        if (now - _noticesAt > 0.1)
        {
            _noticesAt = now;
            _notices = BuildNotices(profile, device, fresh, controller, tel);
        }

        _snapshot = new PedalSnapshot
        {
            Connection = Device.State,
            Port = Device.ConnectedPort,
            DataRateHz = Device.TelemetryRateHz,
            Firmware = Device.FirmwareVersion,
            HasPedalData = fresh,
            GasRaw = device?.GasRaw ?? 0,
            GasPercent = gas * 100,
            BrakeRaw = device?.BrakeRaw ?? 0,
            BrakeKg = device?.BrakeKg ?? 0,
            LoadcellCalibrated = profile.LoadcellCalibrated,
            BrakePercent = brake * 100,
            Hx711Ready = device?.Hx711Ready ?? false,
            Hx711Slow = IsSlowHx711(device),
            ClutchRaw = device?.ClutchRaw ?? 0,
            ClutchPresent = device?.ClutchPresent ?? false,
            ClutchPercent = (clutch ?? 0) * 100,
            ControllerStatus = controller.Status,
            ControllerMessage = controller.StatusMessage,
            ControllerBackend = controller.BackendName,
            AxisTestActive = testActive,
            ControllerFrame = controller.LastFrame,
            ActiveProfile = profile.Name,
            Telemetry = tel,
            MotorBrake = motors.Brake,
            MotorGas = motors.Gas,
            MotorClutch = motors.Clutch,
            Notices = _notices,
            ParseErrors = Device.ParseErrors,
        };
    }

    /// <summary>Ein Messpunkt fuer die Scope-Ansicht. Nicht vorhandene Werte bleiben NaN (Luecke im Diagramm).</summary>
    private void Record(double now, DeviceTelemetry? device, bool fresh, bool brakeValid,
        double gasCalibrated, double brakeCalibrated, double? clutchCalibrated,
        AxisFrame frame, HapticOutput motors, TelemetrySnapshot tel)
    {
        var v = _sample;
        Array.Fill(v, float.NaN);
        var clutchPresent = fresh && device is { ClutchPresent: true };

        if (device == null)
        {
            _lastPacket = null;
            _packetInterval = float.NaN;
            _linesPerRead = float.NaN;
            _deviceInterval = float.NaN;
        }
        else
        {
            if (!ReferenceEquals(device, _lastPacket))
            {
                if (_lastPacket != null) _packetInterval = (float)(device.ReceivedUtc - _lastPacket.ReceivedUtc).TotalMilliseconds;
                _lastPacket = device;
            }
            Set(ScopeSignal.DataAge, Device.TelemetryAge.TotalMilliseconds);
            Set(ScopeSignal.PacketInterval, _packetInterval);
            Set(ScopeSignal.DataRate, Device.TelemetryRateHz);

            // Hoechstwert seit dem letzten Messpunkt; ohne neue Daten bleibt der alte Wert stehen
            var diag = Device.TakeDiagnostics();
            if (diag.LinesPerRead > 0) _linesPerRead = diag.LinesPerRead;
            if (diag.DeviceIntervalMs > 0) _deviceInterval = diag.DeviceIntervalMs;
            Set(ScopeSignal.LinesPerRead, _linesPerRead);
            Set(ScopeSignal.DeviceInterval, _deviceInterval);
            if (diag.LostPackets >= 0) Set(ScopeSignal.LostPackets, diag.LostPackets);
        }

        if (fresh && device != null)
        {
            Set(ScopeSignal.GasRaw, device.GasRaw);
            Set(ScopeSignal.GasCalibrated, gasCalibrated * 100);
            if (brakeValid)
            {
                Set(ScopeSignal.BrakeRaw, device.BrakeRaw);
                Set(ScopeSignal.BrakeKg, device.BrakeKg);
                Set(ScopeSignal.BrakeCalibrated, brakeCalibrated * 100);
            }
            if (clutchPresent) Set(ScopeSignal.ClutchRaw, device.ClutchRaw);
            if (clutchCalibrated is { } cc) Set(ScopeSignal.ClutchCalibrated, cc * 100);
        }

        Set(ScopeSignal.GasOutput, frame.Gas * 100);
        Set(ScopeSignal.BrakeOutput, frame.Brake * 100);
        if (frame.Clutch is { } clutchOut) Set(ScopeSignal.ClutchOutput, clutchOut * 100);
        Set(ScopeSignal.MotorBrake, motors.Brake.Value);
        Set(ScopeSignal.MotorGas, motors.Gas.Value);
        Set(ScopeSignal.MotorClutch, motors.Clutch.Value);

        var receiving = tel is { State: TelemetryState.Receiving, Data: not null };
        if (receiving)
        {
            var d = tel.Data!;
            Set(ScopeSignal.GameGas, d.Gas * 100);
            Set(ScopeSignal.GameBrake, d.Brake * 100);
            Set(ScopeSignal.GameClutch, d.Clutch * 100);
            if (d.AbsActive is { } abs) Set(ScopeSignal.GameAbs, abs ? (d.AbsStrength ?? 1) * 100 : 0);
            if (d.TcActive is { } tc) Set(ScopeSignal.GameTc, tc ? (d.TcStrength ?? 1) * 100 : 0);
            Set(ScopeSignal.GameSpeed, d.SpeedKmh);
            Set(ScopeSignal.GameGear, d.Gear);
            Set(ScopeSignal.GameWheelSlip, d.WheelSlip);
        }

        Scope.Add(now, v, new ScopeFlags(Device.IsConnected, device?.Hx711Ready ?? false, IsSlowHx711(device), receiving));

        void Set(ScopeSignal signal, double? value)
        {
            if (value is { } x) v[(int)signal] = (float)x;
        }
    }

    private static void Configure(AxisFilter f, FilterSettings s)
    {
        f.Smoothing = s.Smoothing;
        f.SpikeFilter = s.SpikeFilter;
        f.SpikeThreshold = s.SpikeThreshold;
    }

    private IReadOnlyList<Notice> BuildNotices(Profile p, DeviceTelemetry? device, bool fresh, IGameController controller, TelemetrySnapshot tel)
    {
        var list = new List<Notice>();

        if (!Device.IsConnected) list.Add(new Notice("warn.noDevice", true));
        else if (!fresh) list.Add(new Notice("warn.noData", true));
        else
        {
            if (device != null && !device.Hx711Ready) list.Add(new Notice("warn.hx711", true));
            if (IsSlowHx711(device)) list.Add(new Notice("info.hx711Slow", false));
            if (device != null && !device.ClutchPresent) list.Add(new Notice("info.noClutch", false));
        }

        foreach (var (key, cal) in new[] { ("warn.calibGas", p.Gas), ("warn.calibBrake", p.Brake) })
            if (!cal.IsValid) list.Add(new Notice(key, true));
        if (p.ClutchEnabled && !p.Clutch.IsValid) list.Add(new Notice("warn.calibClutch", true));

        if (controller.Status != ControllerStatus.Ready) list.Add(new Notice("warn.controller", true, controller.StatusMessage));
        if (tel.State == TelemetryState.Error) list.Add(new Notice("warn.telemetry", true, tel.Message));
        return list;
    }

    /// <summary>HX711 arbeitet, aber mit 10 SPS statt 80 SPS.</summary>
    private static bool IsSlowHx711(DeviceTelemetry? d) => d is { Hx711Ready: true, Hx711Rate: > 0 and < 40 };

    // ---- Winmm Timer -------------------------------------------------------------------------------

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint ms);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint ms);
}
