using SimPedals.Core.Logging;

namespace SimPedals.Core.Telemetry;

/// <summary>
/// Waehlt den passenden Spieladapter, fragt ihn zyklisch ab und bestimmt den Telemetriezustand.
/// <see cref="TelemetrySnapshot.Data"/> ist ausschliesslich im Zustand <see cref="TelemetryState.Receiving"/> gesetzt,
/// damit nie veraltete Werte Effekte ausloesen.
/// </summary>
public sealed class TelemetryManager : IDisposable
{
    private readonly List<ITelemetryAdapter> _adapters;
    private readonly ILog _log;
    private readonly TimeProvider _time;

    private ITelemetryAdapter? _active;
    private DateTime _lastDetect = DateTime.MinValue;
    private TelemetryData? _lastData;
    private DateTime? _lastPacket;
    private bool _gotAny;
    private volatile TelemetrySnapshot _current = TelemetrySnapshot.NoGame;

    private CancellationTokenSource? _cts;
    private Task? _loop;

    public TelemetryManager(IEnumerable<ITelemetryAdapter> adapters, ILog? log = null, TimeProvider? time = null)
    {
        _adapters = adapters.ToList();
        _log = log ?? NullLog.Instance;
        _time = time ?? TimeProvider.System;
    }

    public bool Enabled { get; set; } = true;
    public double PollHz { get; set; } = 60;
    public TimeSpan StaleAfter { get; set; } = TimeSpan.FromSeconds(1);

    public TelemetrySnapshot Current => _current;

    public event Action<TelemetrySnapshot>? Changed;

    public void Start()
    {
        if (_loop != null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _loop = Task.Run(() => RunAsync(token));
    }

    public void Stop()
    {
        var cts = _cts;
        if (cts == null) return;
        cts.Cancel();
        try { _loop?.Wait(TimeSpan.FromSeconds(2)); } catch { /* ignorieren */ }
        cts.Dispose();
        _cts = null;
        _loop = null;
        DeactivateAdapter();
        Publish(TelemetrySnapshot.NoGame);
    }

    public void Dispose()
    {
        Stop();
        foreach (var a in _adapters) a.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { Tick(); }
            catch (Exception ex) { _log.Error("Fehler im Telemetrie-Thread", ex); }

            var hz = Math.Clamp(PollHz, 5, 200);
            try { await Task.Delay(TimeSpan.FromSeconds(1.0 / hz), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Ein Abfrageschritt (oeffentlich, damit Tests ihn deterministisch aufrufen koennen).</summary>
    public void Tick()
    {
        var now = _time.GetUtcNow().UtcDateTime;

        if (!Enabled)
        {
            DeactivateAdapter();
            Publish(TelemetrySnapshot.NoGame);
            return;
        }

        if (_active == null || now - _lastDetect >= TimeSpan.FromSeconds(1))
        {
            _lastDetect = now;
            Detect();
        }

        var adapter = _active;
        if (adapter == null)
        {
            Publish(TelemetrySnapshot.NoGame);
            return;
        }

        PollResult result;
        try
        {
            result = adapter.Poll();
        }
        catch (Exception ex)
        {
            _log.Warn($"{adapter.Name}: Abruf fehlgeschlagen", ex);
            result = PollResult.Failed(ex.Message);
        }

        if (result.Error != null)
        {
            Publish(new TelemetrySnapshot(TelemetryState.Error, adapter.Game, result.Error, null, _lastPacket));
            return;
        }

        if (result.Data != null && result.IsNew)
        {
            _lastData = result.Data;
            _lastPacket = now;
            _gotAny = true;
        }

        if (!_gotAny || _lastData == null)
        {
            Publish(new TelemetrySnapshot(TelemetryState.GameDetected, adapter.Game, result.Message ?? "Warte auf Telemetrie.", null, null));
            return;
        }

        if (now - _lastPacket!.Value > StaleAfter)
        {
            Publish(new TelemetrySnapshot(TelemetryState.Stale, adapter.Game, "Keine neuen Telemetriedaten.", null, _lastPacket));
            return;
        }

        if (!_lastData.IsLive || (result.Data != null && !result.Data.IsLive))
        {
            Publish(new TelemetrySnapshot(TelemetryState.GameDetected, adapter.Game, result.Message ?? "Spiel nicht live.", null, _lastPacket));
            return;
        }

        Publish(new TelemetrySnapshot(TelemetryState.Receiving, adapter.Game, "", _lastData, _lastPacket));
    }

    private void Detect()
    {
        ITelemetryAdapter? found = null;
        foreach (var a in _adapters)
        {
            bool running;
            try { running = a.IsGameRunning(); }
            catch { running = false; }
            if (running) { found = a; break; }
        }

        if (ReferenceEquals(found, _active)) return;

        DeactivateAdapter();
        if (found != null)
        {
            _log.Info($"Spiel erkannt: {found.Name}");
            try
            {
                found.Start();
                _active = found;
            }
            catch (Exception ex)
            {
                _log.Warn($"{found.Name}: Start fehlgeschlagen", ex);
                _active = null;
            }
        }
    }

    private void DeactivateAdapter()
    {
        var a = _active;
        _active = null;
        _lastData = null;
        _lastPacket = null;
        _gotAny = false;
        if (a == null) return;
        try { a.Stop(); }
        catch (Exception ex) { _log.Warn($"{a.Name}: Stop fehlgeschlagen", ex); }
    }

    private void Publish(TelemetrySnapshot snapshot)
    {
        var old = _current;
        _current = snapshot;
        if (old.State != snapshot.State || old.Game != snapshot.Game)
        {
            _log.Info($"Telemetrie: {old.State} -> {snapshot.State} ({snapshot.Game}) {snapshot.Message}".TrimEnd());
            try { Changed?.Invoke(snapshot); } catch { /* Abonnenten duerfen nicht stoeren */ }
        }
    }
}
