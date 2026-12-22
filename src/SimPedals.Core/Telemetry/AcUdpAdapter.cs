using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace SimPedals.Core.Telemetry;

/// <summary>
/// Parser fuer das RTCarInfo-Paket der Assetto-Corsa-UDP-Schnittstelle (Port 9996).
/// Das Paket enthaelt ein Feld <c>size</c>. Damit wird das Layout ueberprueft (natuerliche 4-Byte-Ausrichtung
/// bzw. gepackt); passt keines, wird das Paket abgelehnt statt falsch interpretiert.
/// </summary>
public static class AcRtCarInfoParser
{
    private sealed record Layout(int Size, int Speed, int AbsInAction, int TcInAction, int Gas, int Brake, int Clutch, int Gear);

    // identifier(char) + size(int) + speed_Kmh/Mph/Ms(float) + 6 bools + accG[3] + 4 ints + gas,brake,clutch,rpm,steer + gear
    private static readonly Layout Natural = new(4, 8, 21, 22, 56, 60, 64, 76);
    private static readonly Layout Packed = new(1, 5, 18, 19, 51, 55, 59, 71);

    public const int MinLength = 80;

    public static bool TryParse(ReadOnlySpan<byte> packet, DateTime nowUtc, out TelemetryData? data, out string? error)
    {
        data = null;
        error = null;
        if (packet.Length < MinLength) { error = $"Paket zu kurz ({packet.Length} Byte)"; return false; }
        if (packet[0] != (byte)'a') { error = "Unerwartete Kennung im Paket"; return false; }

        Layout? layout = null;
        foreach (var l in new[] { Natural, Packed })
        {
            if (BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(l.Size, 4)) == packet.Length) { layout = l; break; }
        }
        if (layout == null) { error = "Paketlayout unbekannt (size-Feld passt nicht zur Paketlaenge)"; return false; }

        var gas = F(packet, layout.Gas);
        var brake = F(packet, layout.Brake);
        var clutch = F(packet, layout.Clutch);
        var speed = F(packet, layout.Speed);
        if (!Plausible01(gas) || !Plausible01(brake) || !Plausible01(clutch) || !float.IsFinite(speed))
        {
            error = "Ungueltige Werte im Paket";
            return false;
        }

        data = new TelemetryData
        {
            Game = GameKind.AssettoCorsa,
            TimestampUtc = nowUtc,
            // Die AC-UDP-Schnittstelle liefert nur Ein/Aus-Flags, keine Eingriffsstaerke.
            AbsActive = packet[layout.AbsInAction] != 0,
            TcActive = packet[layout.TcInAction] != 0,
            SpeedKmh = speed,
            Gas = Math.Clamp(gas, 0, 1),
            Brake = Math.Clamp(brake, 0, 1),
            Clutch = Math.Clamp(clutch, 0, 1),
            Gear = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(layout.Gear, 4)),
        };
        return true;
    }

    private static float F(ReadOnlySpan<byte> s, int o) => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(s.Slice(o, 4)));
    private static bool Plausible01(float v) => float.IsFinite(v) && v >= -0.01f && v <= 1.01f;
}

/// <summary>Assetto Corsa (Original) ueber die Remote-Telemetry-UDP-Schnittstelle auf 127.0.0.1:9996.</summary>
public sealed class AcUdpAdapter : ITelemetryAdapter
{
    private const int Port = 9996;
    private const int OpHandshake = 0, OpSubscribeUpdate = 1, OpDismiss = 3;

    private readonly Func<bool> _isRunning;
    private readonly IPEndPoint _server = new(IPAddress.Loopback, Port);
    private UdpClient? _udp;
    private bool _subscribed;
    private DateTime _lastHandshake = DateTime.MinValue;
    private DateTime _lastPacket = DateTime.MinValue;
    private int _badPackets;
    private string? _lastError;

    public AcUdpAdapter(Func<bool>? isRunning = null) =>
        _isRunning = isRunning ?? (() => GameProcesses.IsAnyRunning(GameProcesses.AcProcessNames));

    public GameKind Game => GameKind.AssettoCorsa;
    public string Name => "Assetto Corsa (UDP 9996)";

    public bool IsGameRunning() => _isRunning();

    public void Start()
    {
        Stop();
        _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        _subscribed = false;
        _lastHandshake = DateTime.MinValue;
        _badPackets = 0;
    }

    public void Stop()
    {
        if (_udp == null) return;
        try
        {
            if (_subscribed) Send(OpDismiss);
        }
        catch
        {
            // ignorieren
        }
        try { _udp.Dispose(); } catch { /* ignorieren */ }
        _udp = null;
        _subscribed = false;
    }

    public PollResult Poll()
    {
        var udp = _udp;
        if (udp == null) return PollResult.Waiting("UDP nicht gestartet.");

        try
        {
            var now = DateTime.UtcNow;
            if (_subscribed && now - _lastPacket > TimeSpan.FromSeconds(3)) _subscribed = false;
            if (!_subscribed && now - _lastHandshake > TimeSpan.FromSeconds(2))
            {
                _lastHandshake = now;
                Send(OpHandshake);
            }

            TelemetryData? latest = null;
            while (udp.Available > 0)
            {
                var ep = new IPEndPoint(IPAddress.Any, 0);
                var bytes = udp.Receive(ref ep);

                if (!_subscribed)
                {
                    // Antwort auf den Handshake (Fahrzeug-/Streckeninfo). Jede Antwort bestaetigt, dass AC lauscht.
                    if (bytes.Length >= 8)
                    {
                        Send(OpSubscribeUpdate);
                        _subscribed = true;
                        _lastPacket = now;
                    }
                    continue;
                }

                if (AcRtCarInfoParser.TryParse(bytes, now, out var data, out var error) && data != null)
                {
                    latest = data;
                    _lastPacket = now;
                    _badPackets = 0;
                    _lastError = null;
                }
                else
                {
                    _lastError = error;
                    if (++_badPackets >= 25) return PollResult.Failed("UDP-Paketformat nicht erkannt: " + error);
                }
            }

            if (latest != null) return new PollResult(latest, true);
            return PollResult.Waiting(_subscribed ? null : "Warte auf Antwort von Assetto Corsa (UDP-Handshake).");
        }
        catch (SocketException ex)
        {
            return PollResult.Failed("UDP-Fehler: " + ex.Message);
        }
        catch (ObjectDisposedException)
        {
            return PollResult.Waiting();
        }
    }

    private void Send(int operation)
    {
        // Handshaker: int identifier, int version, int operationId (little endian)
        Span<byte> buffer = stackalloc byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(buffer[..4], 1);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.Slice(4, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.Slice(8, 4), operation);
        _udp?.Send(buffer, _server);
    }

    public void Dispose() => Stop();
}
