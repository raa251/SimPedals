using System.Globalization;
using System.Text;
using System.Text.Json;
using SimPedals.Core.Settings;

namespace SimPedals.Core.Statistics;

/// <summary>
/// Ein Schritt der Echtzeitschleife. Pedalwerte 0..1 (kalibriert, ungefiltert, ohne Achsentest), null = nicht verfuegbar.
/// Motorwerte sind die tatsaechlich gesendeten PWM-Werte 0..255.
/// </summary>
public readonly record struct UsageSample(
    double Dt,
    bool Connected,
    bool DataFresh,
    double? Gas,
    double? Brake,
    double? Clutch,
    double? BrakeKg,
    byte MotorBrake,
    byte MotorGas,
    byte MotorClutch,
    bool GameReceiving,
    bool AbsActive,
    bool TcActive,
    int? Gear);

public enum MotorSlot { Brake, Gas, Clutch }

/// <summary>
/// Betriebsstundenzaehler und Statistik. <see cref="Add"/> laeuft im Echtzeit-Thread,
/// alle anderen Methoden duerfen von beliebigen Threads aufgerufen werden.
/// </summary>
public sealed class UsageTracker
{
    public const double PressOn = 0.10;
    public const double PressOff = 0.05;
    public const double FullOn = 0.95;
    public const double FullOff = 0.85;
    public const int MaxDays = 90;

    private const double MaxStep = 0.25;        // laengere Pausen (Standby) werden nicht mitgezaehlt
    private const double ActiveHold = 5.0;
    private const double EffectGap = 0.6;       // laenger als die Pulspause bei 1 Hz (0,5 s)
    private const double TravelStep = 0.01;     // Rauschen unter 1 % zaehlt nicht als Weg

    private sealed class PedalState
    {
        public bool Pressed, Full;
        public double Peak;
        public double? Anchor;
    }

    private sealed class MotorState
    {
        public bool InEffect;
        public double EffectSeconds, Gap;
    }

    private readonly object _lock = new();
    private readonly object _saveLock = new();
    private readonly Func<DateTime> _today;
    private readonly PedalState[] _pedals = { new(), new(), new() };
    private readonly MotorState[] _motors = { new(), new(), new() };

    private UsageData _data = new();
    private StatCounters _session = new();
    private DayStats? _day;
    private double _activeLeft;
    private bool _wasConnected, _abs, _tc;
    private int? _gear;

    public UsageTracker(Func<DateTime>? today = null)
    {
        _today = today ?? (() => DateTime.Now);
        _data.Since = DateText(_today());
    }

    private static string DateText(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public void Load(string path, Action<string>? onProblem = null)
    {
        var data = JsonStore.LoadOrDefault(path, () => new UsageData(), onProblem);
        data.Total ??= new();
        data.Total.Normalize();
        data.Days ??= new();
        data.Days.RemoveAll(d => d == null);
        foreach (var d in data.Days)
        {
            d.Counters ??= new();
            d.Counters.Normalize();
        }
        lock (_lock)
        {
            if (string.IsNullOrEmpty(data.Since)) data.Since = DateText(_today());
            _data = data;
            _day = null;
        }
    }

    public void Save(string path)
    {
        lock (_saveLock)
        {
            UsageData copy;
            lock (_lock) copy = Clone(_data);
            JsonStore.Save(path, copy);
        }
    }

    public void Add(in UsageSample s)
    {
        if (!double.IsFinite(s.Dt) || s.Dt <= 0) return;
        var dt = Math.Min(s.Dt, MaxStep);

        lock (_lock)
        {
            var day = Today();
            var t = new Targets(_data.Total, _session, day);

            var connected = s.Connected && !_wasConnected;
            var lost = !s.Connected && _wasConnected;
            _wasConnected = s.Connected;

            var live = s.Connected && s.DataFresh;
            var gas = live ? s.Gas : null;
            var brake = live ? s.Brake : null;
            var clutch = live ? s.Clutch : null;

            if (gas > PressOn || brake > PressOn || clutch > PressOn) _activeLeft = ActiveHold;
            var active = live && _activeLeft > 0;
            _activeLeft = live ? Math.Max(0, _activeLeft - dt) : 0;

            // Ereignisse aus der Telemetrie: nur Wechsel zaehlen
            var abs = s.GameReceiving && s.AbsActive;
            var tc = s.GameReceiving && s.TcActive;
            var gear = s.GameReceiving ? s.Gear : null;
            var absStart = abs && !_abs;
            var tcStart = tc && !_tc;
            var shift = gear != null && _gear != null && gear != _gear;
            _abs = abs;
            _tc = tc;
            _gear = gear;

            foreach (var c in t)
            {
                c.AppSeconds += dt;
                if (live) c.OperatingSeconds += dt;
                if (active) c.ActiveSeconds += dt;
                if (s.GameReceiving) c.GameSeconds += dt;
                if (connected) c.Connections++;
                if (lost) c.ConnectionLosses++;
                if (absStart) c.AbsEvents++;
                if (tcStart) c.TcEvents++;
                if (shift) c.GearShifts++;
            }

            Pedal(t, 0, gas, null, dt);
            Pedal(t, 1, brake, live ? s.BrakeKg : null, dt);
            Pedal(t, 2, clutch, null, dt);

            Motor(t, MotorSlot.Brake, s.Connected ? s.MotorBrake : (byte)0, dt);
            Motor(t, MotorSlot.Gas, s.Connected ? s.MotorGas : (byte)0, dt);
            Motor(t, MotorSlot.Clutch, s.Connected ? s.MotorClutch : (byte)0, dt);
        }
    }

    private readonly record struct Targets(StatCounters A, StatCounters B, StatCounters C)
    {
        public Enumerator GetEnumerator() => new(this);

        public struct Enumerator(Targets t)
        {
            private int _i = -1;
            public bool MoveNext() => ++_i < 3;
            public readonly StatCounters Current => _i == 0 ? t.A : _i == 1 ? t.B : t.C;
        }
    }

    private void Pedal(Targets t, int index, double? value, double? kg, double dt)
    {
        var st = _pedals[index];
        if (value is not { } v || !double.IsFinite(v))
        {
            // Datenluecke: angefangene Betaetigung verwerfen, sonst entstehen Phantomzaehlungen
            st.Pressed = st.Full = false;
            st.Peak = 0;
            st.Anchor = null;
            return;
        }

        var pressStart = !st.Pressed && v > PressOn;
        var pressEnd = st.Pressed && v < PressOff;
        var fullStart = !st.Full && v >= FullOn;
        if (pressStart) { st.Pressed = true; st.Peak = v; }
        if (st.Pressed) st.Peak = Math.Max(st.Peak, v);
        if (fullStart) st.Full = true;
        else if (st.Full && v < FullOff) st.Full = false;

        double travel = 0;
        if (st.Anchor is not { } anchor) st.Anchor = v;
        else if (Math.Abs(v - anchor) >= TravelStep)
        {
            travel = Math.Abs(v - anchor);
            st.Anchor = v;
        }

        var peak = Math.Clamp(st.Peak, 0, 1);
        var bin = Math.Min((int)(peak * PedalStats.PeakBins), PedalStats.PeakBins - 1);

        foreach (var c in t)
        {
            var p = index == 0 ? c.Gas : index == 1 ? c.Brake : c.Clutch;
            if (pressStart) p.Actuations++;
            if (fullStart) p.FullPresses++;
            if (v > PressOff) p.PressedSeconds += dt;
            if (v >= FullOn) p.FullSeconds += dt;
            p.Travel += travel;
            if (kg is { } force && double.IsFinite(force)) p.MaxKg = Math.Max(p.MaxKg, force);
            if (pressEnd)
            {
                p.PeakSum += peak;
                p.PeakCount++;
                p.PeakHistogram[bin]++;
            }
        }

        if (pressEnd) { st.Pressed = false; st.Peak = 0; }
    }

    private void Motor(Targets t, MotorSlot slot, byte value, double dt)
    {
        var st = _motors[(int)slot];
        var on = value > 0;
        var start = false;

        if (on)
        {
            start = !st.InEffect;
            if (start) { st.InEffect = true; st.EffectSeconds = 0; }
            else st.EffectSeconds += st.Gap; // Pulspause gehoert zur Effektdauer
            st.EffectSeconds += dt;
            st.Gap = 0;
        }
        else if (st.InEffect)
        {
            st.Gap += dt;
            if (st.Gap >= EffectGap) st.InEffect = false;
        }

        if (!on) return;
        var level = value / 255.0;
        foreach (var c in t)
        {
            var m = Select(c, slot);
            m.RunSeconds += dt;
            m.FullLoadSeconds += dt * level;
            if (start) m.Effects++;
            m.LongestEffectSeconds = Math.Max(m.LongestEffectSeconds, st.EffectSeconds);
            m.MaxPercent = Math.Max(m.MaxPercent, level * 100);
        }
    }

    private static MotorStats Select(StatCounters c, MotorSlot slot) => slot switch
    {
        MotorSlot.Brake => c.MotorBrake,
        MotorSlot.Gas => c.MotorGas,
        _ => c.MotorClutch,
    };

    private StatCounters Today()
    {
        var date = DateText(_today());
        if (_day?.Date != date)
        {
            _day = _data.Days.Find(d => d.Date == date);
            if (_day == null)
            {
                _day = new DayStats { Date = date };
                _data.Days.Add(_day);
                _data.Days.Sort((a, b) => string.CompareOrdinal(a.Date, b.Date));
                while (_data.Days.Count > MaxDays) _data.Days.RemoveAt(0);
            }
        }
        return _day.Counters;
    }

    // ---- Abfragen (liefern immer Kopien) -----------------------------------------------------------

    public string Since { get { lock (_lock) return _data.Since; } }

    public StatCounters Total() { lock (_lock) return Clone(_data.Total); }

    public StatCounters Session() { lock (_lock) return Clone(_session); }

    public StatCounters Day(DateTime date)
    {
        var text = DateText(date);
        lock (_lock) return _data.Days.Find(d => d.Date == text) is { } d ? Clone(d.Counters) : new StatCounters();
    }

    public IReadOnlyList<DayStats> Days() { lock (_lock) return Clone(_data.Days); }

    // ---- Zuruecksetzen -----------------------------------------------------------------------------

    /// <summary>Nach einem Motortausch: Zaehler dieses Motors ueberall loeschen.</summary>
    public void ResetMotor(MotorSlot slot)
    {
        lock (_lock)
        {
            foreach (var c in _data.Days.Select(d => d.Counters).Append(_data.Total).Append(_session))
            {
                if (slot == MotorSlot.Brake) c.MotorBrake = new();
                else if (slot == MotorSlot.Gas) c.MotorGas = new();
                else c.MotorClutch = new();
            }
        }
    }

    public void ResetAll()
    {
        lock (_lock)
        {
            _data = new UsageData { Since = DateText(_today()) };
            _session = new();
            _day = null;
        }
    }

    // ---- Export ------------------------------------------------------------------------------------

    /// <summary>Tageswerte als CSV (Semikolon, Dezimalpunkt).</summary>
    public string ToCsv()
    {
        var sb = new StringBuilder(
            "date;operating_h;active_h;game_h;gas_presses;brake_presses;clutch_presses;brake_full_presses;brake_max_kg;" +
            "motor_brake_min;motor_gas_min;motor_clutch_min;abs_events;tc_events;gear_shifts\n");
        foreach (var d in Days())
        {
            var c = d.Counters;
            sb.AppendLine(string.Join(';', new object[]
            {
                d.Date, N(c.OperatingSeconds / 3600), N(c.ActiveSeconds / 3600), N(c.GameSeconds / 3600),
                c.Gas.Actuations, c.Brake.Actuations, c.Clutch.Actuations, c.Brake.FullPresses, N(c.Brake.MaxKg),
                N(c.MotorBrake.RunSeconds / 60), N(c.MotorGas.RunSeconds / 60), N(c.MotorClutch.RunSeconds / 60),
                c.AbsEvents, c.TcEvents, c.GearShifts,
            }));
        }
        return sb.ToString();

        static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static T Clone<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, JsonStore.Options), JsonStore.Options)!;
}
