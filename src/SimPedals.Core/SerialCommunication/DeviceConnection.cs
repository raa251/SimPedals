using System.Diagnostics;
using SimPedals.Core.Logging;
using SimPedals.Core.Models;

namespace SimPedals.Core.SerialCommunication;

public enum ConnectionState
{
    Disconnected, // getrennt (kein Verbindungswunsch)
    Searching,    // sucht / verbindet
    Connected,
    Lost,         // Verbindung abgerissen, Wiederverbindung folgt
}

public readonly record struct ReceiveDiagnostics(int LinesPerRead, long DeviceIntervalMs, long LostPackets);

public sealed class DeviceConnectionOptions
{
    /// <summary>"auto" = alle COM-Ports pruefen, sonst ein fester Port (z. B. "COM5").</summary>
    public string PortName { get; set; } = "auto";
    public int BaudRate { get; set; } = 115200;
    public bool AutoConnect { get; set; } = true;

    /// <summary>Abstand der Motorbefehle (haelt den Firmware-Sicherheitstimeout ruhig).</summary>
    public TimeSpan KeepAliveInterval { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Keine gueltige Nachricht seit dieser Zeit = Verbindung verloren.</summary>
    public TimeSpan DataTimeout { get; set; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>Wartezeit auf eine Antwort beim Testen eines Ports.</summary>
    public TimeSpan ProbeTimeout { get; set; } = TimeSpan.FromMilliseconds(1500);

    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// Verwaltet die USB-Serial-Verbindung zum ESP32: Auto-Erkennung, Datenwatchdog, Wiederverbindung,
/// Motor-Keepalive und Sicherheitsabschaltung. Alle Events kommen von Hintergrundthreads.
/// </summary>
public sealed class DeviceConnection : IDisposable
{
    private sealed class Link
    {
        public Link(ISerialTransport transport) => Transport = transport;
        public ISerialTransport Transport { get; }
        public LineAssembler Assembler { get; } = new();
        public TaskCompletionSource<bool> FirstMessage { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public long LastRxTimestamp;
        public volatile bool Faulted;
        public long LastSequence = -1;
        public long LastDeviceMs = -1;
        public string? FaultReason;
    }

    private readonly ISerialTransportFactory _factory;
    private readonly ILog _log;
    private readonly object _sendLock = new();

    private CancellationTokenSource? _cts;
    private Thread? _loop;
    private volatile Link? _link;
    private volatile bool _wantConnection;
    private volatile bool _reconnectRequested;
    private string? _lastGoodPort;

    private volatile DeviceTelemetry? _latest;
    private int _motorBrake, _motorGas, _motorClutch;
    private int _state = (int)ConnectionState.Disconnected;
    private long _telemetryCounter;
    private long _parseErrors;
    private long _lastParseErrorLog;
    private double _rateHz;
    private string? _connectedPort;
    private string? _firmware;
    private long _lastTelemetryTicks;
    private readonly object _diagnosticsLock = new();
    private int _maxLinesPerRead;
    private long _maxDeviceIntervalMs;
    private long _lostPackets;

    public DeviceConnection(ISerialTransportFactory factory, ILog? log = null, DeviceConnectionOptions? options = null)
    {
        _factory = factory;
        _log = log ?? NullLog.Instance;
        Options = options ?? new DeviceConnectionOptions();
    }

    public DeviceConnectionOptions Options { get; }

    public ConnectionState State => (ConnectionState)Volatile.Read(ref _state);
    public bool IsConnected => State == ConnectionState.Connected;
    public string? ConnectedPort => _connectedPort;
    public double TelemetryRateHz => Volatile.Read(ref _rateHz);
    public string? FirmwareVersion => _firmware;
    public long ParseErrors => Interlocked.Read(ref _parseErrors);

    /// <summary>Letzte Pedaldaten; null wenn nicht verbunden.</summary>
    public DeviceTelemetry? LatestTelemetry => IsConnected ? _latest : null;

    /// <summary>Alter der letzten Telemetrie (nur sinnvoll, wenn verbunden).</summary>
    public TimeSpan TelemetryAge
    {
        get
        {
            var t = Interlocked.Read(ref _lastTelemetryTicks);
            return t == 0 ? TimeSpan.MaxValue : Stopwatch.GetElapsedTime(t);
        }
    }

    /// <summary>
    /// Empfangsdiagnose: Hoechstwerte seit dem letzten Aufruf (0 = nichts Neues) und verlorene Pakete seit
    /// Programmstart (-1 = die Firmware sendet keinen Paketzaehler).
    /// </summary>
    public ReceiveDiagnostics TakeDiagnostics()
    {
        lock (_diagnosticsLock)
        {
            var result = new ReceiveDiagnostics(_maxLinesPerRead, _maxDeviceIntervalMs,
                _link is { LastSequence: >= 0 } ? _lostPackets : -1);
            _maxLinesPerRead = 0;
            _maxDeviceIntervalMs = 0;
            return result;
        }
    }

    public event Action<ConnectionState>? StateChanged;
    public event Action<DeviceTelemetry>? TelemetryReceived;
    public event Action<DeviceConfig>? ConfigReceived;

    /// <summary>Verbindung steht (nach erster gueltiger Nachricht). Gut fuer "Konfiguration senden".</summary>
    public event Action? SessionStarted;

    // ---- Steuerung -------------------------------------------------------------------------------

    public void Start()
    {
        if (_loop != null) return;
        _wantConnection = Options.AutoConnect;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        // Eigener Thread statt ThreadPool: Keepalive und Watchdog duerfen nicht warten, wenn der Pool ausgelastet ist.
        _loop = new Thread(() => Run(token)) { Name = "SimPedals-Serial", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _loop.Start();
    }

    public void Stop()
    {
        var cts = _cts;
        var loop = _loop;
        if (cts == null) return;
        _wantConnection = false;
        cts.Cancel();
        try { loop?.Join(TimeSpan.FromSeconds(3)); } catch { /* ignorieren */ }
        cts.Dispose();
        _cts = null;
        _loop = null;
    }

    /// <summary>Manuell verbinden (auch wenn AutoConnect aus ist).</summary>
    public void ConnectNow() => _wantConnection = true;

    /// <summary>Verbindung trennen und nicht automatisch wiederverbinden.</summary>
    public void Disconnect() => _wantConnection = false;

    /// <summary>Aktuelle Verbindung schliessen und neu aufbauen (z. B. nach Portwechsel).</summary>
    public void Reconnect()
    {
        _reconnectRequested = true;
        _wantConnection = true;
    }

    public void Dispose() => Stop();

    // ---- Befehle ---------------------------------------------------------------------------------

    /// <summary>Motorwerte (0..255). Nur im Zustand Connected wirksam, sonst immer 0.</summary>
    public void SetMotors(byte brake, byte gas, byte clutch)
    {
        if (!IsConnected) brake = gas = clutch = 0;
        Volatile.Write(ref _motorBrake, brake);
        Volatile.Write(ref _motorGas, gas);
        Volatile.Write(ref _motorClutch, clutch);
    }

    public bool RequestConfig() => TrySend(Commands.GetConfig);
    public bool SendConfig(DeviceConfig config) => TrySend(Commands.Config(config));
    public bool Tare() => TrySend(Commands.Tare);
    public bool Ping() => TrySend(Commands.Ping);

    private bool TrySend(string line)
    {
        var link = _link;
        if (link == null || link.Faulted || State != ConnectionState.Connected) return false;
        return SendLine(link, line);
    }

    private bool SendLine(Link link, string line)
    {
        try
        {
            lock (_sendLock)
            {
                if (!link.Transport.IsOpen) return false;
                link.Transport.WriteLine(line);
            }
            return true;
        }
        catch (Exception ex)
        {
            link.Faulted = true;
            link.FaultReason = "Schreibfehler: " + ex.Message;
            return false;
        }
    }

    // ---- Verbindungsschleife ---------------------------------------------------------------------

    private void Run(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (!_wantConnection)
            {
                SetState(ConnectionState.Disconnected);
                Delay(TimeSpan.FromMilliseconds(200), ct);
                continue;
            }

            Link? link = null;
            var sessionEnded = false;
            try
            {
                SetState(ConnectionState.Searching);
                link = Connect(ct);
                if (link != null)
                {
                    RunSession(link, ct);
                    sessionEnded = true;
                }
            }
            catch (OperationCanceledException)
            {
                // Beenden
            }
            catch (Exception ex)
            {
                _log.Error("Fehler in der Verbindungsschleife", ex);
            }
            finally
            {
                if (link != null) Teardown(link);
            }

            if (ct.IsCancellationRequested) break;

            if (sessionEnded && _wantConnection) SetState(ConnectionState.Lost);
            Delay(Options.RetryDelay, ct);
        }

        SetState(ConnectionState.Disconnected);
    }

    /// <summary>Wartet ohne ThreadPool; kehrt beim Abbruch sofort zurueck (Aufrufer prueft ct).</summary>
    private static void Delay(TimeSpan delay, CancellationToken ct) => ct.WaitHandle.WaitOne(delay);

    private Link? Connect(CancellationToken ct)
    {
        IEnumerable<string> ports;
        var configured = Options.PortName;
        if (string.IsNullOrWhiteSpace(configured) || configured.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            var all = _factory.GetPortNames().ToList();
            if (_lastGoodPort != null && all.Remove(_lastGoodPort)) all.Insert(0, _lastGoodPort);
            ports = all;
        }
        else
        {
            ports = new[] { configured };
        }

        foreach (var port in ports)
        {
            ct.ThrowIfCancellationRequested();
            if (!_wantConnection) return null;

            ISerialTransport? transport = null;
            try
            {
                transport = _factory.Create(port, Options.BaudRate);
                var link = new Link(transport);
                transport.DataReceived += text => OnData(link, text);
                transport.Faulted += ex =>
                {
                    link.Faulted = true;
                    link.FaultReason = ex.Message;
                };
                transport.Open();
                Interlocked.Exchange(ref link.LastRxTimestamp, Stopwatch.GetTimestamp());

                SendLine(link, Commands.Ping);
                var answered = link.FirstMessage.Task.Wait((int)Options.ProbeTimeout.TotalMilliseconds, ct);
                if (answered && !link.Faulted)
                {
                    _lastGoodPort = port;
                    return link;
                }

                _log.Debug($"{port}: keine gueltige Antwort, ueberspringe");
            }
            catch (OperationCanceledException)
            {
                transport?.Dispose();
                throw;
            }
            catch (Exception ex)
            {
                _log.Debug($"{port}: Oeffnen fehlgeschlagen ({ex.Message})");
            }

            transport?.Dispose();
        }

        return null;
    }

    private void RunSession(Link link, CancellationToken ct)
    {
        _link = link;
        _connectedPort = link.Transport.PortName;
        _log.Info($"Verbunden mit ESP32 auf {link.Transport.PortName}");
        SetState(ConnectionState.Connected);
        Interlocked.Exchange(ref _telemetryCounter, 0);

        RaiseSafe(() => SessionStarted?.Invoke());
        SendLine(link, Commands.GetConfig);

        var lastKeepAlive = 0L;
        var rateStart = Stopwatch.GetTimestamp();
        string reason = "Beendet";

        while (true)
        {
            if (ct.IsCancellationRequested) { reason = "Anwendung beendet"; break; }
            if (!_wantConnection) { reason = "Getrennt (Benutzer)"; break; }
            if (_reconnectRequested) { _reconnectRequested = false; reason = "Neuverbindung angefordert"; break; }
            if (link.Faulted) { reason = link.FaultReason ?? "Schnittstellenfehler"; break; }

            var now = Stopwatch.GetTimestamp();
            var sinceRx = Stopwatch.GetElapsedTime(Interlocked.Read(ref link.LastRxTimestamp), now);
            if (sinceRx > Options.DataTimeout) { reason = $"Keine Daten seit {sinceRx.TotalMilliseconds:0} ms"; break; }

            if (Stopwatch.GetElapsedTime(lastKeepAlive, now) >= Options.KeepAliveInterval)
            {
                lastKeepAlive = now;
                var cmd = Commands.Motors(
                    (byte)Volatile.Read(ref _motorBrake),
                    (byte)Volatile.Read(ref _motorGas),
                    (byte)Volatile.Read(ref _motorClutch));
                SendLine(link, cmd);
            }

            var rateElapsed = Stopwatch.GetElapsedTime(rateStart, now);
            if (rateElapsed >= TimeSpan.FromSeconds(1))
            {
                var count = Interlocked.Exchange(ref _telemetryCounter, 0);
                Volatile.Write(ref _rateHz, count / rateElapsed.TotalSeconds);
                rateStart = now;
            }

            Delay(TimeSpan.FromMilliseconds(10), ct);
        }

        _log.Warn($"Verbindung beendet: {reason}");
    }

    /// <summary>Alle Motoren aus, Port schliessen, Zustand zuruecksetzen.</summary>
    private void Teardown(Link link)
    {
        Volatile.Write(ref _motorBrake, 0);
        Volatile.Write(ref _motorGas, 0);
        Volatile.Write(ref _motorClutch, 0);

        // Best effort: der Firmware-Timeout schaltet die Motoren ohnehin ab, falls der Port schon weg ist.
        if (!link.Faulted && link.Transport.IsOpen)
        {
            SendLine(link, Commands.Motors(0, 0, 0));
            SendLine(link, Commands.Stop);
        }

        _link = null;
        _connectedPort = null;
        _latest = null;
        Interlocked.Exchange(ref _lastTelemetryTicks, 0);
        Volatile.Write(ref _rateHz, 0);
        try { link.Transport.Dispose(); } catch { /* ignorieren */ }
    }

    // ---- Empfang ---------------------------------------------------------------------------------

    private void OnData(Link link, string text)
    {
        List<string> lines = new();
        try
        {
            lock (link.Assembler) link.Assembler.Append(text, lines);
        }
        catch (Exception ex)
        {
            _log.Warn("Fehler beim Zerlegen der Seriendaten", ex);
            return;
        }

        lock (_diagnosticsLock) _maxLinesPerRead = Math.Max(_maxLinesPerRead, lines.Count);
        foreach (var line in lines) HandleLine(link, line);
    }

    private void HandleLine(Link link, string line)
    {
        if (!JsonLineParser.TryParse(line, DateTime.UtcNow, out var message, out var error) || message == null)
        {
            Interlocked.Increment(ref _parseErrors);
            var nowTicks = Stopwatch.GetTimestamp();
            var last = Interlocked.Read(ref _lastParseErrorLog);
            if (last == 0 || Stopwatch.GetElapsedTime(last, nowTicks) > TimeSpan.FromSeconds(5))
            {
                Interlocked.Exchange(ref _lastParseErrorLog, nowTicks);
                _log.Debug($"Ungueltige Zeile ignoriert: {error}");
            }
            return;
        }

        Interlocked.Exchange(ref link.LastRxTimestamp, Stopwatch.GetTimestamp());
        link.FirstMessage.TrySetResult(true);

        switch (message)
        {
            case TelemetryMessage t:
                Track(link, t.Telemetry);
                _latest = t.Telemetry;
                Interlocked.Exchange(ref _lastTelemetryTicks, Stopwatch.GetTimestamp());
                Interlocked.Increment(ref _telemetryCounter);
                RaiseSafe(() => TelemetryReceived?.Invoke(t.Telemetry));
                break;
            case ConfigMessage c:
                RaiseSafe(() => ConfigReceived?.Invoke(c.Config));
                break;
            case GenericMessage g:
                if (!string.IsNullOrEmpty(g.FirmwareVersion)) _firmware = g.FirmwareVersion;
                break;
        }
    }

    private void Track(Link link, DeviceTelemetry t)
    {
        lock (_diagnosticsLock)
        {
            if (t.Sequence >= 0)
            {
                // kleinerer Zaehler = Neustart des ESP32, kein Verlust
                if (link.LastSequence >= 0 && t.Sequence > link.LastSequence)
                    _lostPackets += t.Sequence - link.LastSequence - 1;
                link.LastSequence = t.Sequence;
            }

            if (t.DeviceMs >= 0)
            {
                if (link.LastDeviceMs >= 0 && t.DeviceMs > link.LastDeviceMs)
                    _maxDeviceIntervalMs = Math.Max(_maxDeviceIntervalMs, t.DeviceMs - link.LastDeviceMs);
                link.LastDeviceMs = t.DeviceMs;
            }
        }
    }

    private void RaiseSafe(Action action)
    {
        try { action(); }
        catch (Exception ex) { _log.Error("Fehler in Ereignisbehandlung", ex); }
    }

    private void SetState(ConnectionState state)
    {
        var old = (ConnectionState)Interlocked.Exchange(ref _state, (int)state);
        if (old == state) return;
        _log.Info($"Verbindungsstatus: {old} -> {state}");
        RaiseSafe(() => StateChanged?.Invoke(state));
    }
}
