using System.Globalization;
using SimPedals.Core.Localization;
using SimPedals.Core.Services;
using SimPedals.Core.Telemetry;

namespace SimPedals.App.ViewModels;

/// <summary>Eine Zeile "Wert vom Spiel". Fehlende Werte werden ausdruecklich als "nicht geliefert" gezeigt.</summary>
public sealed class TelemetryRow : ObservableObject
{
    private string _value = "–";
    public TelemetryRow(string labelKey) => LabelKey = labelKey;
    public string LabelKey { get; }
    public string Label => Loc.Instance.T(LabelKey);
    public string Value { get => _value; private set => Set(ref _value, value); }
    public void Update(string v) => Value = v;
    public void LanguageChanged() => Raise(nameof(Label));
}

public sealed class TelemetryViewModel : PageViewModel
{
    private readonly AppCore _core;
    private readonly StatusChip _state = new("row.telemetry");
    private readonly StatusChip _game = new("row.game");
    private string _message = "";

    private readonly TelemetryRow _abs = new("tel.abs"), _tc = new("tel.tc"), _speed = new("tel.speed"),
        _gas = new("tel.gas"), _brake = new("tel.brake"), _clutch = new("tel.clutch"), _gear = new("tel.gear"),
        _pressure = new("tel.pressure"), _slip = new("tel.slip");

    public TelemetryViewModel(AppCore core)
    {
        _core = core;
        Header = new[] { _state, _game };
        Rows = new[] { _abs, _tc, _speed, _gas, _brake, _clutch, _gear, _pressure, _slip };
    }

    public override string TitleKey => "nav.telemetry";

    public IReadOnlyList<StatusChip> Header { get; }
    public IReadOnlyList<TelemetryRow> Rows { get; }
    public string Message { get => _message; private set => Set(ref _message, value); }

    public bool Enabled
    {
        get => _core.Profiles.Active.Telemetry.Enabled;
        set
        {
            _core.Profiles.Active.Telemetry.Enabled = value;
            _core.NotifyProfileEdited(telemetryChanged: true);
            Raise();
        }
    }

    public double StaleSeconds
    {
        get => Math.Round(_core.Profiles.Active.Telemetry.StaleSeconds, 1);
        set
        {
            _core.Profiles.Active.Telemetry.StaleSeconds = Math.Clamp(value, 0.2, 10);
            _core.NotifyProfileEdited(telemetryChanged: true);
            Raise();
        }
    }

    public override void Refresh(PedalSnapshot s)
    {
        var t = s.Telemetry;
        _state.Update(StatusFormatter.Telemetry(s));
        _game.Update((StatusFormatter.Game(t.Game), t.Game == GameKind.None ? StatusLevel.Idle : StatusLevel.Ok));
        Message = t.Message;

        // Werte nur im Zustand Receiving; sonst keine Anzeige (keine erfundenen oder alten Werte)
        var d = t.State == TelemetryState.Receiving ? t.Data : null;
        _abs.Update(Flag(d?.AbsActive, d?.AbsStrength));
        _tc.Update(Flag(d?.TcActive, d?.TcStrength));
        _speed.Update(Num(d, d?.SpeedKmh, "0", " km/h"));
        _gas.Update(Pct(d?.Gas));
        _brake.Update(Pct(d?.Brake));
        _clutch.Update(Pct(d?.Clutch));
        _gear.Update(d?.Gear is { } g ? g.ToString(CultureInfo.CurrentCulture) : Missing(d));
        _pressure.Update(Num(d, d?.BrakePressure, "0.00", ""));
        _slip.Update(Num(d, d?.WheelSlip, "0.00", ""));
    }

    private static string Missing(object? d) => d == null ? "–" : Loc.Instance.T("tel.notProvided");

    private static string Num(TelemetryData? d, double? v, string fmt, string unit) =>
        v is { } x ? x.ToString(fmt, CultureInfo.CurrentCulture) + unit : Missing(d);

    private static string Pct(double? v) => v is { } x ? (x * 100).ToString("0", CultureInfo.CurrentCulture) + " %" : "–";

    private static string Flag(bool? active, double? strength)
    {
        if (active is null) return "–";
        var l = Loc.Instance;
        if (!active.Value) return l.T("tel.off");
        return strength is { } s ? l.T("tel.onStrength", (s * 100).ToString("0", CultureInfo.CurrentCulture)) : l.T("tel.on");
    }

    public override void OnProfileChanged()
    {
        Raise(nameof(Enabled));
        Raise(nameof(StaleSeconds));
    }

    public override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        foreach (var r in Rows) r.LanguageChanged();
        foreach (var h in Header) h.LanguageChanged();
    }
}
