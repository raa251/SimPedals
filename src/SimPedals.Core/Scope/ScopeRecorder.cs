namespace SimPedals.Core.Scope;

/// <summary>
/// Dauerhafte Aufzeichnung aller Signale in einem begrenzten Puffer (aelteste Daten fallen heraus).
/// <see cref="Add"/> wird vom Echtzeit-Thread aufgerufen, <see cref="Capture"/> von der Oberflaeche.
/// </summary>
public sealed class ScopeRecorder
{
    /// <summary>Hoechste Aufzeichnungsrate; schnellere Aufrufe werden uebersprungen.</summary>
    public const double MaxRateHz = 200;

    private const int MaxEvents = 2000;
    private const double GapMs = 100;           // 5 fehlende Pakete bei 50 Hz
    private const float SpikeThreshold = 25;    // Prozentpunkte
    private const double PostTriggerSeconds = 2;

    private readonly object _lock = new();
    private readonly List<ScopeChunk> _chunks = new();
    private readonly List<ScopeEvent> _events = new();
    private int _lastChunkCount;
    private double _historySeconds;
    private double _lastTime = double.NegativeInfinity;

    private ScopeFlags _previous;
    private bool _hasPrevious;
    private bool _inGap;
    private readonly SpikeDetector _gas = new(), _brake = new(), _clutch = new();

    private bool _armed;
    private ScopeEvent? _trigger;
    private (ScopeData Data, ScopeEvent Event)? _capture;

    public ScopeRecorder(DateTime? startUtc = null, double historyMinutes = 10)
    {
        StartUtc = startUtc ?? DateTime.UtcNow;
        SetHistory(historyMinutes);
    }

    public DateTime StartUtc { get; }

    public void SetHistory(double minutes)
    {
        lock (_lock)
        {
            _historySeconds = Math.Clamp(minutes, 0.1, 60) * 60;
            Trim();
        }
    }

    /// <summary>Automatisch einfrieren: beim naechsten Fehlerereignis wird die Aufzeichnung 2 s spaeter festgehalten.</summary>
    public bool TriggerArmed
    {
        get { lock (_lock) return _armed; }
        set
        {
            lock (_lock)
            {
                _armed = value;
                _trigger = null;
                if (value) _capture = null;
            }
        }
    }

    /// <summary>Liefert die vom Ausloeser festgehaltene Aufzeichnung einmal ab.</summary>
    public bool TryTakeTriggered(out ScopeData data, out ScopeEvent trigger)
    {
        lock (_lock)
        {
            (data, trigger) = _capture ?? (ScopeData.Empty, new ScopeEvent(0, ScopeEventKind.Marker));
            var had = _capture != null;
            _capture = null;
            return had;
        }
    }

    public void Add(double time, ReadOnlySpan<float> values, ScopeFlags flags)
    {
        if (values.Length != ScopeSignals.Count) throw new ArgumentException("Falsche Signalanzahl", nameof(values));

        lock (_lock)
        {
            // 0,5 ms Toleranz, damit eine Schleife mit genau MaxRateHz nicht jeden zweiten Wert verliert
            if (time - _lastTime < 1.0 / MaxRateHz - 0.0005) return;
            _lastTime = time;

            var newChunk = _chunks.Count == 0 || _lastChunkCount == ScopeChunk.Size;
            if (newChunk)
            {
                _chunks.Add(new ScopeChunk());
                _lastChunkCount = 0;
            }
            var chunk = _chunks[^1];
            chunk.Time[_lastChunkCount] = time;
            for (var i = 0; i < values.Length; i++) chunk.Values[i][_lastChunkCount] = values[i];
            _lastChunkCount++;
            if (newChunk) Trim();

            Detect(time, values, flags);

            if (_trigger != null && time - _trigger.Time >= PostTriggerSeconds)
            {
                _capture = (CaptureLocked(), _trigger);
                _trigger = null;
                _armed = false;
            }
        }
    }

    public void AddMarker(double time)
    {
        lock (_lock) AddEvent(new ScopeEvent(time, ScopeEventKind.Marker));
    }

    public ScopeData Capture()
    {
        lock (_lock) return CaptureLocked();
    }

    public void Clear()
    {
        lock (_lock)
        {
            _chunks.Clear();
            _events.Clear();
            _lastChunkCount = 0;
            _trigger = null;
            _capture = null;
        }
    }

    private ScopeData CaptureLocked()
    {
        var count = _chunks.Count == 0 ? 0 : (_chunks.Count - 1) * ScopeChunk.Size + _lastChunkCount;
        return new ScopeData(_chunks.ToArray(), count, _events.ToArray(), StartUtc);
    }

    private void Trim()
    {
        // Nur ganze Bloecke, deren neuester Wert aelter als die gewuenschte Laenge ist
        var drop = 0;
        while (drop < _chunks.Count - 1 && _lastTime - _chunks[drop].Time[ScopeChunk.Size - 1] > _historySeconds) drop++;
        if (drop == 0) return;
        _chunks.RemoveRange(0, drop);
        var oldest = _chunks[0].Time[0];
        _events.RemoveAll(e => e.Time < oldest);
    }

    private void AddEvent(ScopeEvent e)
    {
        _events.Add(e);
        if (_events.Count > MaxEvents) _events.RemoveAt(0);
        if (_armed && _trigger == null && e.Kind is not (ScopeEventKind.Marker or ScopeEventKind.ConnectionRestored))
            _trigger = e;
    }

    private void Detect(double time, ReadOnlySpan<float> values, ScopeFlags flags)
    {
        if (_hasPrevious)
        {
            if (_previous.Connected && !flags.Connected) AddEvent(new ScopeEvent(time, ScopeEventKind.ConnectionLost));
            if (!_previous.Connected && flags.Connected) AddEvent(new ScopeEvent(time, ScopeEventKind.ConnectionRestored));
            if (_previous.Hx711Ready && !flags.Hx711Ready && flags.Connected) AddEvent(new ScopeEvent(time, ScopeEventKind.Hx711NotReady));
            if (_previous.TelemetryReceiving && !flags.TelemetryReceiving) AddEvent(new ScopeEvent(time, ScopeEventKind.TelemetryLost));
        }
        _previous = flags;
        _hasPrevious = true;

        var gap = flags.Connected && values[(int)ScopeSignal.DataAge] > GapMs;
        if (gap && !_inGap) AddEvent(new ScopeEvent(time, ScopeEventKind.DataGap));
        _inGap = gap;

        CheckSpike(_gas, time, values, ScopeSignal.GasCalibrated, 0.03);
        CheckSpike(_brake, time, values, ScopeSignal.BrakeCalibrated, flags.Hx711Slow ? 0.12 : 0.03);
        CheckSpike(_clutch, time, values, ScopeSignal.ClutchCalibrated, 0.03);
    }

    private void CheckSpike(SpikeDetector d, double time, ReadOnlySpan<float> values, ScopeSignal signal, double maxSeconds)
    {
        if (d.Process(time, values[(int)signal], maxSeconds) is { } at) AddEvent(new ScopeEvent(at, ScopeEventKind.Spike, signal));
    }

    /// <summary>Spitze = Sprung weg und sofort wieder zurueck, innerhalb von ein bis zwei Paketen.</summary>
    private sealed class SpikeDetector
    {
        private float _before = float.NaN, _current = float.NaN;
        private double _since;

        public double? Process(double time, float value, double maxSeconds)
        {
            if (float.IsNaN(value))
            {
                _before = _current = float.NaN;
                return null;
            }
            if (value == _current) return null;

            double? spike = null;
            var up = _current - _before;
            var down = _current - value;
            if (time - _since <= maxSeconds && Math.Abs(up) > SpikeThreshold && Math.Abs(down) > SpikeThreshold && Math.Sign(up) == Math.Sign(down))
                spike = _since;

            _before = _current;
            _current = value;
            _since = time;
            return spike;
        }
    }
}
