using SimPedals.Core.Localization;
using SimPedals.Core.GameController;
using SimPedals.Core.SerialCommunication;
using SimPedals.Core.Services;
using SimPedals.Core.Telemetry;

namespace SimPedals.App.ViewModels;

public enum StatusLevel { Idle, Ok, Warn, Bad }

/// <summary>Ein Eintrag der Statusleiste (Punkt + Beschriftung + Wert).</summary>
public sealed class StatusChip : ObservableObject
{
    private string _value = "";
    private StatusLevel _level = StatusLevel.Idle;

    public StatusChip(string labelKey) => LabelKey = labelKey;

    public string LabelKey { get; }
    public string Label => Loc.Instance.T(LabelKey);
    public string Value { get => _value; private set => Set(ref _value, value); }
    public StatusLevel Level { get => _level; private set => Set(ref _level, value); }

    public void Update((string Text, StatusLevel Level) status)
    {
        Value = status.Text;
        Level = status.Level;
    }

    public void LanguageChanged() => Raise(nameof(Label));
}

public sealed record NoticeItem(string Text, bool Critical);

/// <summary>Einheitliche Texte/Farben fuer Statusanzeigen (Statusleiste und Dashboard).</summary>
public static class StatusFormatter
{
    private static Loc L => Loc.Instance;

    public static (string, StatusLevel) Connection(PedalSnapshot s) => s.Connection switch
    {
        ConnectionState.Connected => (L.T("conn.connected"), StatusLevel.Ok),
        ConnectionState.Searching => (L.T("conn.searching"), StatusLevel.Warn),
        ConnectionState.Lost => (L.T("conn.lost"), StatusLevel.Bad),
        _ => (L.T("conn.disconnected"), StatusLevel.Idle),
    };

    public static (string, StatusLevel) Port(PedalSnapshot s) =>
        s.Connection == ConnectionState.Connected && s.Port != null ? (s.Port, StatusLevel.Ok) : ("–", StatusLevel.Idle);

    public static (string, StatusLevel) Controller(PedalSnapshot s) => s.ControllerStatus switch
    {
        ControllerStatus.Ready => (s.ControllerBackend, StatusLevel.Ok),
        ControllerStatus.NotConnected => (L.T("ctrl.notConnected"), StatusLevel.Idle),
        _ => (L.T("ctrl.problem"), StatusLevel.Bad),
    };

    public static (string, StatusLevel) Hx711(PedalSnapshot s)
    {
        if (!s.HasPedalData) return ("–", StatusLevel.Idle);
        if (s.Hx711Slow) return (L.T("hx.readySlow"), StatusLevel.Ok);
        return s.Hx711Ready ? (L.T("hx.ready"), StatusLevel.Ok) : (L.T("hx.notReady"), StatusLevel.Bad);
    }

    public static (string, StatusLevel) Telemetry(PedalSnapshot s) => s.Telemetry.State switch
    {
        TelemetryState.NoGame => (L.T("tel.noGame"), StatusLevel.Idle),
        TelemetryState.GameDetected => (L.T("tel.detected"), StatusLevel.Warn),
        TelemetryState.Receiving => (L.T("tel.receiving"), StatusLevel.Ok),
        TelemetryState.Stale => (L.T("tel.stale"), StatusLevel.Warn),
        _ => (L.T("tel.error"), StatusLevel.Bad),
    };

    public static string Game(GameKind game) => game switch
    {
        GameKind.AssettoCorsaCompetizione => "Assetto Corsa Competizione",
        GameKind.AssettoCorsa => "Assetto Corsa",
        _ => "–",
    };

    public static string NoticeText(Notice n) =>
        n.Arg == null ? L.T(n.Key) : $"{L.T(n.Key)}: {n.Arg}";

    public static IReadOnlyList<NoticeItem> Notices(IReadOnlyList<Notice> notices) =>
        notices.Select(n => new NoticeItem(NoticeText(n), n.Critical)).ToArray();
}
