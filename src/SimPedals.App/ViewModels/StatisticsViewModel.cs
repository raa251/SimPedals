using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using SimPedals.App.Services;
using SimPedals.Core.Localization;
using SimPedals.Core.Services;
using SimPedals.Core.Statistics;

namespace SimPedals.App.ViewModels;

/// <summary>Tabellenzeile mit drei Werten (Gas/Bremse/Kupplung bzw. die drei Motoren oder Sitzung/Heute/Gesamt).</summary>
public sealed class StatRow : ObservableObject
{
    private string _a = "", _b = "", _c = "";
    public StatRow(string key) => Key = key;
    public string Key { get; }
    public string Label => Loc.Instance.T(Key);
    public string A { get => _a; private set => Set(ref _a, value); }
    public string B { get => _b; private set => Set(ref _b, value); }
    public string C { get => _c; private set => Set(ref _c, value); }

    public void Update(string a, string b, string c) { A = a; B = b; C = c; }
    public void LanguageChanged() => Raise(nameof(Label));
}

public sealed record StatBar(string Label, double Percent, string Value);

public sealed class StatisticsViewModel : PageViewModel
{
    private const int DaysShown = 14;

    private readonly AppCore _core;
    private readonly IAppServices _ui;
    private readonly Stopwatch _since = new();
    private int _range = 2; // 0 = Sitzung, 1 = Heute, 2 = Gesamt
    private string _sinceText = "", _message = "";
    private IReadOnlyList<StatBar> _gasPeaks = Array.Empty<StatBar>();
    private IReadOnlyList<StatBar> _brakePeaks = Array.Empty<StatBar>();
    private IReadOnlyList<StatBar> _clutchPeaks = Array.Empty<StatBar>();
    private IReadOnlyList<StatBar> _days = Array.Empty<StatBar>();

    public StatisticsViewModel(AppCore core, IAppServices ui)
    {
        _core = core;
        _ui = ui;
        TimeRows = Rows("stat.operating", "stat.active", "stat.game", "stat.app");
        PedalRows = Rows("stat.presses", "stat.perHour", "stat.fullPresses", "stat.pressedTime", "stat.fullTime",
            "stat.travel", "stat.avgPeak", "stat.maxForce");
        MotorRows = Rows("stat.runTime", "stat.fullLoad", "stat.avgLevel", "stat.maxLevel", "stat.effects", "stat.longest");
        EventRows = Rows("stat.abs", "stat.tc", "stat.shifts", "stat.connections", "stat.losses");

        ExportCommand = new RelayCommand(Export);
        ResetCommand = new RelayCommand(ResetAll);
        ResetMotorBrakeCommand = new RelayCommand(() => ResetMotor(MotorSlot.Brake, "stat.motorBrake"));
        ResetMotorGasCommand = new RelayCommand(() => ResetMotor(MotorSlot.Gas, "stat.motorGas"));
        ResetMotorClutchCommand = new RelayCommand(() => ResetMotor(MotorSlot.Clutch, "stat.motorClutch"));
    }

    public override string TitleKey => "nav.statistics";

    private static IReadOnlyList<StatRow> Rows(params string[] keys) => keys.Select(k => new StatRow(k)).ToList();

    public IReadOnlyList<StatRow> TimeRows { get; }
    public IReadOnlyList<StatRow> PedalRows { get; }
    public IReadOnlyList<StatRow> MotorRows { get; }
    public IReadOnlyList<StatRow> EventRows { get; }

    public IReadOnlyList<StatBar> GasPeaks { get => _gasPeaks; private set => Set(ref _gasPeaks, value); }
    public IReadOnlyList<StatBar> BrakePeaks { get => _brakePeaks; private set => Set(ref _brakePeaks, value); }
    public IReadOnlyList<StatBar> ClutchPeaks { get => _clutchPeaks; private set => Set(ref _clutchPeaks, value); }
    public IReadOnlyList<StatBar> Days { get => _days; private set => Set(ref _days, value); }

    public string SinceText { get => _sinceText; private set => Set(ref _sinceText, value); }
    public string Message { get => _message; private set => Set(ref _message, value); }

    public bool ShowSession { get => _range == 0; set { if (value) SetRange(0); } }
    public bool ShowToday { get => _range == 1; set { if (value) SetRange(1); } }
    public bool ShowTotal { get => _range == 2; set { if (value) SetRange(2); } }

    public ICommand ExportCommand { get; }
    public ICommand ResetCommand { get; }
    public ICommand ResetMotorBrakeCommand { get; }
    public ICommand ResetMotorGasCommand { get; }
    public ICommand ResetMotorClutchCommand { get; }

    public override void OnShown() => Update();

    /// <summary>Zweimal pro Sekunde reicht fuer Zaehler.</summary>
    public override void Refresh(PedalSnapshot snapshot)
    {
        if (!_since.IsRunning || _since.ElapsedMilliseconds >= 500) Update();
    }

    public override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        foreach (var row in TimeRows.Concat(PedalRows).Concat(MotorRows).Concat(EventRows)) row.LanguageChanged();
        Update();
    }

    private void SetRange(int range)
    {
        _range = range;
        Raise(nameof(ShowSession));
        Raise(nameof(ShowToday));
        Raise(nameof(ShowTotal));
        Update();
    }

    private void Update()
    {
        _since.Restart();
        var stats = _core.Statistics;
        var session = stats.Session();
        var today = stats.Day(DateTime.Now);
        var total = stats.Total();
        var c = _range == 0 ? session : _range == 1 ? today : total;

        SinceText = Loc.Instance.T("stat.since", Date(stats.Since));

        TimeRows[0].Update(Time(session.OperatingSeconds), Time(today.OperatingSeconds), Time(total.OperatingSeconds));
        TimeRows[1].Update(Time(session.ActiveSeconds), Time(today.ActiveSeconds), Time(total.ActiveSeconds));
        TimeRows[2].Update(Time(session.GameSeconds), Time(today.GameSeconds), Time(total.GameSeconds));
        TimeRows[3].Update(Time(session.AppSeconds), Time(today.AppSeconds), Time(total.AppSeconds));

        var pedals = new[] { c.Gas, c.Brake, c.Clutch };
        Pedal(0, p => Count(p.Actuations));
        Pedal(1, p => c.ActiveSeconds >= 60 ? (p.Actuations / (c.ActiveSeconds / 3600)).ToString("N0") : "–");
        Pedal(2, p => Count(p.FullPresses));
        Pedal(3, p => Time(p.PressedSeconds));
        Pedal(4, p => Time(p.FullSeconds));
        Pedal(5, p => p.Travel.ToString("N0"));
        Pedal(6, p => p.PeakCount > 0 ? p.AveragePeak.ToString("P0") : "–");
        PedalRows[7].Update("–", c.Brake.MaxKg > 0 ? c.Brake.MaxKg.ToString("N1") + " kg" : "–", "–");

        var motors = new[] { c.MotorBrake, c.MotorGas, c.MotorClutch };
        Motor(0, m => Time(m.RunSeconds));
        Motor(1, m => Time(m.FullLoadSeconds));
        Motor(2, m => m.RunSeconds > 0 ? m.AveragePercent.ToString("N0") + " %" : "–");
        Motor(3, m => m.RunSeconds > 0 ? m.MaxPercent.ToString("N0") + " %" : "–");
        Motor(4, m => Count(m.Effects));
        Motor(5, m => m.LongestEffectSeconds.ToString("N1") + " s");

        Event(0, x => x.AbsEvents);
        Event(1, x => x.TcEvents);
        Event(2, x => x.GearShifts);
        Event(3, x => x.Connections);
        Event(4, x => x.ConnectionLosses);

        GasPeaks = Histogram(c.Gas);
        BrakePeaks = Histogram(c.Brake);
        ClutchPeaks = Histogram(c.Clutch);
        Days = DayBars(stats.Days());

        void Pedal(int row, Func<PedalStats, string> f) => PedalRows[row].Update(f(pedals[0]), f(pedals[1]), f(pedals[2]));
        void Motor(int row, Func<MotorStats, string> f) => MotorRows[row].Update(f(motors[0]), f(motors[1]), f(motors[2]));
        void Event(int row, Func<StatCounters, long> f) => EventRows[row].Update(Count(f(session)), Count(f(today)), Count(f(total)));
    }

    private static string Count(long value) => value.ToString("N0");

    /// <summary>"0:42 min" unter einer Stunde, sonst "12,3 h".</summary>
    internal static string Time(double seconds)
    {
        if (seconds >= 3600) return (seconds / 3600).ToString("N1") + " h";
        var s = (int)Math.Max(0, seconds);
        return $"{s / 60}:{s % 60:00} min";
    }

    private static string Date(string iso) =>
        DateTime.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToShortDateString()
            : iso;

    private static IReadOnlyList<StatBar> Histogram(PedalStats p)
    {
        var max = p.PeakHistogram.Max();
        return p.PeakHistogram
            .Select((n, i) => new StatBar($"{i * 10}–{(i + 1) * 10} %", max > 0 ? n * 100.0 / max : 0, Count(n)))
            .ToList();
    }

    private static IReadOnlyList<StatBar> DayBars(IReadOnlyList<DayStats> days)
    {
        var byDate = days.ToDictionary(d => d.Date, d => d.Counters);
        var list = Enumerable.Range(0, DaysShown)
            .Select(i => DateTime.Now.Date.AddDays(i - DaysShown + 1))
            .Select(d => (Day: d, Counters: byDate.GetValueOrDefault(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))))
            .ToList();
        var max = list.Max(x => x.Counters?.OperatingSeconds ?? 0);
        return list.Select(x =>
        {
            var seconds = x.Counters?.OperatingSeconds ?? 0;
            var detail = x.Counters == null ? "" : "  ·  " + Loc.Instance.T("stat.dayDetail", Count(x.Counters.Brake.Actuations));
            return new StatBar(x.Day.ToString("ddd dd.MM."), max > 0 ? seconds * 100 / max : 0, Time(seconds) + detail);
        }).ToList();
    }

    private void Export()
    {
        var path = _ui.PickSaveFile("CSV (*.csv)|*.csv", "SimPedals-Statistik.csv");
        if (path == null) return;
        try
        {
            File.WriteAllText(path, _core.Statistics.ToCsv());
            Message = Loc.Instance.T("stat.exported");
        }
        catch (Exception ex) { Message = ex.Message; }
    }

    private void ResetAll()
    {
        if (!_ui.Confirm(Loc.Instance.T("stat.reset"), Loc.Instance.T("stat.resetConfirm"))) return;
        _core.Statistics.ResetAll();
        _core.SaveStatistics();
        Update();
    }

    private void ResetMotor(MotorSlot slot, string nameKey)
    {
        if (!_ui.Confirm(Loc.Instance.T("stat.resetMotor"), Loc.Instance.T("stat.resetMotorConfirm", Loc.Instance.T(nameKey)))) return;
        _core.Statistics.ResetMotor(slot);
        _core.SaveStatistics();
        Update();
    }
}
