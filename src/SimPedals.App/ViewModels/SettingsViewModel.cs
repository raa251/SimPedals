using System.Collections.ObjectModel;
using System.Text;
using System.Windows.Input;
using SimPedals.App.Services;
using SimPedals.Core.GameController;
using SimPedals.Core.Localization;
using SimPedals.Core.Logging;
using SimPedals.Core.SerialCommunication;
using SimPedals.Core.Services;
using SimPedals.Core.Settings;

namespace SimPedals.App.ViewModels;

public sealed record LanguageItem(string Id, string Name);

/// <summary>Allgemeine Einstellungen. Aenderungen werden mit "Uebernehmen" aktiv (Port, Baudrate, Backend, Sprache ...).</summary>
public sealed class SettingsViewModel : PageViewModel
{
    private readonly AppCore _core;
    private readonly IAppServices _ui;
    private readonly AppSettings _s;
    private string _firmware = "–";
    private string _logText = "";
    private string _message = "";
    private int _logTick;

    public SettingsViewModel(AppCore core, IAppServices ui)
    {
        _core = core;
        _ui = ui;
        _s = core.Settings;
        RefreshPortsCommand = new RelayCommand(RefreshPorts);
        ApplyCommand = new RelayCommand(Apply);
        ConnectCommand = new RelayCommand(() => _core.Device.ConnectNow());
        DisconnectCommand = new RelayCommand(() => _core.Device.Disconnect());
        ReconnectCommand = new RelayCommand(() => _core.Device.Reconnect());
        OpenLogFolderCommand = new RelayCommand(() => _ui.OpenFolder(_core.Paths.LogDirectory));
        OpenDataFolderCommand = new RelayCommand(() => _ui.OpenFolder(_core.Paths.Root));
        RefreshPorts();
        RefreshLog();
    }

    public override string TitleKey => "nav.settings";

    public ObservableCollection<string> Ports { get; } = new();
    public IReadOnlyList<int> BaudRates { get; } = new[] { 9600, 57600, 115200, 230400, 460800, 921600 };
    public IReadOnlyList<LanguageItem> Languages { get; } = new[] { new LanguageItem("de", "Deutsch"), new LanguageItem("en", "English") };
    public IReadOnlyList<BackendInfo> Backends => GameControllerFactory.Backends;
    public IReadOnlyList<int> ControllerRates { get; } = new[] { 60, 100, 125, 200, 250 };

    public ICommand RefreshPortsCommand { get; }
    public ICommand ApplyCommand { get; }
    public ICommand ConnectCommand { get; }
    public ICommand DisconnectCommand { get; }
    public ICommand ReconnectCommand { get; }
    public ICommand OpenLogFolderCommand { get; }
    public ICommand OpenDataFolderCommand { get; }

    public string PortName { get => _s.PortName; set { _s.PortName = string.IsNullOrWhiteSpace(value) ? "auto" : value; Raise(); } }
    public int BaudRate { get => _s.BaudRate; set { _s.BaudRate = value; Raise(); } }
    public bool AutoConnect { get => _s.AutoConnect; set { _s.AutoConnect = value; Raise(); } }
    public bool StartWithWindows { get => _s.StartWithWindows; set { _s.StartWithWindows = value; Raise(); } }
    public bool StartMinimized { get => _s.StartMinimized; set { _s.StartMinimized = value; Raise(); } }
    public bool CloseToTray { get => _s.CloseToTray; set { _s.CloseToTray = value; Raise(); } }
    public string Language { get => _s.Language; set { _s.Language = value; Raise(); } }
    public bool DarkTheme { get => _s.DarkTheme; set { _s.DarkTheme = value; Raise(); } }
    public double TelemetryHz { get => Math.Round(_s.TelemetryHz); set { _s.TelemetryHz = Math.Clamp(value, 5, 200); Raise(); } }
    public string ControllerBackend { get => _s.ControllerBackend; set { _s.ControllerBackend = value; Raise(); } }
    public int ControllerRateHz { get => _s.ControllerRateHz; set { _s.ControllerRateHz = value; Raise(); } }
    public bool SyncConfigOnConnect { get => _s.SyncConfigOnConnect; set { _s.SyncConfigOnConnect = value; Raise(); } }

    public string Firmware { get => _firmware; private set => Set(ref _firmware, value); }
    public string LogText { get => _logText; private set => Set(ref _logText, value); }
    public string Message { get => _message; private set => Set(ref _message, value); }
    public string Version => AppVersion.Text;

    private void RefreshPorts()
    {
        var current = _s.PortName;
        Ports.Clear();
        Ports.Add("auto");
        try
        {
            foreach (var p in new SerialPortTransportFactory().GetPortNames().OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                Ports.Add(p);
        }
        catch (Exception ex)
        {
            _core.Log.Warn("COM-Ports konnten nicht gelesen werden", ex);
        }
        // gespeicherten, aktuell nicht vorhandenen Port nicht verlieren
        if (!Ports.Contains(current, StringComparer.OrdinalIgnoreCase)) Ports.Add(current);
        Raise(nameof(PortName));
    }

    private void Apply()
    {
        _ui.ApplyTheme(_s.DarkTheme);
        _ui.SetStartWithWindows(_s.StartWithWindows);
        _core.ApplySettings();
        Message = Loc.Instance.T("set.applied");
    }

    private void RefreshLog()
    {
        var entries = (_core.Log as FileLog)?.Recent;
        if (entries == null) { LogText = ""; return; }
        var sb = new StringBuilder();
        foreach (var e in entries.TakeLast(200))
            sb.Append(e.Time.ToString("HH:mm:ss")).Append(" [").Append(e.Level).Append("] ").AppendLine(e.Message);
        LogText = sb.ToString();
    }

    public override void Refresh(PedalSnapshot s)
    {
        Firmware = s.Connection == ConnectionState.Connected && !string.IsNullOrEmpty(s.Firmware) ? s.Firmware! : "–";
        if (++_logTick >= 30) { _logTick = 0; RefreshLog(); }
    }

    public override void OnShown() { RefreshPorts(); RefreshLog(); }
}
