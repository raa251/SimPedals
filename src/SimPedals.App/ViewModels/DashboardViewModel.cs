using System.Globalization;
using SimPedals.Core.Localization;
using SimPedals.Core.Services;

namespace SimPedals.App.ViewModels;

/// <summary>Anzeige eines Pedals (Balken, Prozent, Rohwert, Zusatzinfo).</summary>
public sealed class PedalGaugeViewModel : ObservableObject
{
    private double _percent;
    private string _rawText = "";
    private string _detailText = "";
    private string _statusText = "";
    private bool _available = true;

    public PedalGaugeViewModel(string titleKey) => TitleKey = titleKey;

    public string TitleKey { get; }
    public string Title => Loc.Instance.T(TitleKey);
    public double Percent { get => _percent; private set { if (Set(ref _percent, value)) Raise(nameof(PercentText)); } }
    public string PercentText => Available ? $"{Percent:0} %" : "–";
    public string RawText { get => _rawText; private set => Set(ref _rawText, value); }
    public string DetailText { get => _detailText; private set => Set(ref _detailText, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    /// <summary>false = Pedal nicht verfuegbar (z. B. Kupplung nicht angeschlossen): Anzeige ausgegraut.</summary>
    public bool Available
    {
        get => _available;
        private set
        {
            if (Set(ref _available, value)) Raise(nameof(PercentText));
        }
    }

    public void Update(bool available, double percent, string raw, string detail, string status)
    {
        Available = available;
        Percent = available ? Math.Clamp(percent, 0, 100) : 0;
        RawText = raw;
        DetailText = detail;
        StatusText = status;
    }

    public void LanguageChanged() => Raise(nameof(Title));
}

public sealed class DashboardViewModel : PageViewModel
{
    private readonly AppCore _core;
    private readonly StatusChip _rate = new("row.rate");
    private readonly StatusChip _profile = new("row.profile");
    private readonly StatusChip _game = new("row.game");
    private readonly StatusChip _errors = new("row.parseErrors");
    private readonly StatusChip _esp32 = new("chip.esp32");
    private readonly StatusChip _port = new("chip.port");
    private readonly StatusChip _controller = new("chip.controller");
    private readonly StatusChip _hx711 = new("chip.hx711");
    private readonly StatusChip _telemetry = new("chip.telemetry");

    public DashboardViewModel(AppCore core)
    {
        _core = core;
        Gas = new PedalGaugeViewModel("gauge.gas");
        Brake = new PedalGaugeViewModel("gauge.brake");
        Clutch = new PedalGaugeViewModel("gauge.clutch");
        Rows = new[] { _esp32, _port, _rate, _controller, _hx711, _profile, _game, _telemetry, _errors };
    }

    public override string TitleKey => "nav.dashboard";

    public PedalGaugeViewModel Gas { get; }
    public PedalGaugeViewModel Brake { get; }
    public PedalGaugeViewModel Clutch { get; }

    /// <summary>Statusuebersicht (ESP32, Port, Datenrate, Controller, HX711, Profil, Spiel, Telemetrie).</summary>
    public IReadOnlyList<StatusChip> Rows { get; }

    public override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        Gas.LanguageChanged();
        Brake.LanguageChanged();
        Clutch.LanguageChanged();
        foreach (var row in Rows) row.LanguageChanged();
    }

    public override void Refresh(PedalSnapshot s)
    {
        var p = _core.Profiles.Active;
        var loc = Loc.Instance;
        var live = s.HasPedalData;

        // Gas
        Gas.Update(
            live,
            s.GasPercent,
            live ? loc.T("gauge.raw", s.GasRaw) : "–",
            loc.T("gauge.range", F(p.Gas.RawMin), F(p.Gas.RawMax)),
            live ? "" : loc.T("gauge.noData"));

        // Bremse: Kraft in kg nur wenn die Loadcell kalibriert wurde, die Achse funktioniert auch ohne
        var brakeOk = live && s.Hx711Ready;
        var detail = !live
            ? "–"
            : !s.LoadcellCalibrated
                ? loc.T("gauge.notCalibrated")
                : loc.T("gauge.force", s.BrakeKg.ToString("0.0", CultureInfo.CurrentCulture));
        Brake.Update(
            brakeOk,
            s.BrakePercent,
            live ? loc.T("gauge.rawLoadcell", s.BrakeRaw) : "–",
            detail,
            !live ? loc.T("gauge.noData") : s.Hx711Ready ? "" : loc.T("hx.notReady"));

        // Kupplung: optional
        var clutchOk = live && s.ClutchPresent && p.ClutchEnabled;
        Clutch.Update(
            clutchOk,
            s.ClutchPercent,
            live && s.ClutchPresent ? loc.T("gauge.raw", s.ClutchRaw) : "–",
            live ? loc.T(s.ClutchPresent ? "gauge.connected" : "gauge.notConnected") : "–",
            !live ? loc.T("gauge.noData")
            : !s.ClutchPresent ? loc.T("gauge.unavailable")
            : !p.ClutchEnabled ? loc.T("gauge.disabledInProfile")
            : "");

        _esp32.Update(StatusFormatter.Connection(s));
        _port.Update(StatusFormatter.Port(s));
        _rate.Update(s.Connection == SimPedals.Core.SerialCommunication.ConnectionState.Connected
            ? ($"{s.DataRateHz:0} Hz", s.DataRateHz >= 30 ? StatusLevel.Ok : StatusLevel.Warn)
            : ("–", StatusLevel.Idle));
        _controller.Update(StatusFormatter.Controller(s));
        _hx711.Update(StatusFormatter.Hx711(s));
        _profile.Update((s.ActiveProfile, StatusLevel.Idle));
        _game.Update((StatusFormatter.Game(s.Telemetry.Game), s.Telemetry.Game == SimPedals.Core.Telemetry.GameKind.None ? StatusLevel.Idle : StatusLevel.Ok));
        _telemetry.Update(StatusFormatter.Telemetry(s));
        _errors.Update((s.ParseErrors.ToString(CultureInfo.CurrentCulture), s.ParseErrors == 0 ? StatusLevel.Idle : StatusLevel.Warn));
    }

    private static string F(double v) => v.ToString("0", CultureInfo.CurrentCulture);
}
