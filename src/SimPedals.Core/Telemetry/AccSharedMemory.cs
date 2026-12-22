using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;

namespace SimPedals.Core.Telemetry;

/// <summary>
/// Liest die Felder aus der SPageFilePhysics-Struktur (Shared Memory "acpmf_physics", von AC und ACC genutzt).
/// Die Offsets ergeben sich aus der Feldreihenfolge der bekannten Struktur (4-Byte-Packung, siehe docs/TELEMETRY.md).
/// </summary>
public static class AccPhysicsParser
{
    public const int OffPacketId = 0;
    public const int OffGas = 4;
    public const int OffBrake = 8;
    public const int OffGear = 16;
    public const int OffSpeedKmh = 28;
    public const int OffWheelSlip = 56;      // float[4]
    public const int OffTc = 204;            // float
    public const int OffAbs = 252;           // float
    public const int OffClutch = 364;        // float
    public const int OffTcInAction = 672;    // int (0/1)
    public const int OffAbsInAction = 676;   // int (0/1)
    public const int OffBrakePressure = 716; // float[4] (ACC)

    /// <summary>Mindestlaenge, damit alle Pflichtfelder (bis absInAction) gelesen werden koennen.</summary>
    public const int MinLength = OffAbsInAction + 4;
    public const int BrakePressureLength = OffBrakePressure + 16;

    public static bool TryParse(ReadOnlySpan<byte> page, DateTime nowUtc, GameKind game, out int packetId, out TelemetryData? data)
    {
        packetId = 0;
        data = null;
        if (page.Length < MinLength) return false;

        packetId = ReadInt(page, OffPacketId);
        var gas = ReadFloat(page, OffGas);
        var brake = ReadFloat(page, OffBrake);
        var clutch = ReadFloat(page, OffClutch);
        var speed = ReadFloat(page, OffSpeedKmh);

        // Offensichtlich ungueltige Seite (z. B. noch nicht initialisiert): nichts melden statt Unsinn.
        if (!Plausible01(gas) || !Plausible01(brake) || !Plausible01(clutch) || !double.IsFinite(speed)) return false;

        var absFlag = ReadInt(page, OffAbsInAction) != 0;
        var tcFlag = ReadInt(page, OffTcInAction) != 0;
        var absFloat = ReadFloat(page, OffAbs);
        var tcFloat = ReadFloat(page, OffTc);

        double? pressure = null;
        if (page.Length >= BrakePressureLength) pressure = MaxOf(page, OffBrakePressure);
        var slip = MaxOf(page, OffWheelSlip);

        data = new TelemetryData
        {
            Game = game,
            TimestampUtc = nowUtc,
            AbsActive = absFlag,
            AbsStrength = absFlag ? Strength(absFloat) : 0,
            TcActive = tcFlag,
            TcStrength = tcFlag ? Strength(tcFloat) : 0,
            SpeedKmh = speed,
            Gas = Math.Clamp(gas, 0, 1),
            Brake = Math.Clamp(brake, 0, 1),
            Clutch = Math.Clamp(clutch, 0, 1),
            Gear = ReadInt(page, OffGear),
            BrakePressure = pressure,
            WheelSlip = double.IsFinite(slip) ? slip : null,
        };
        return true;
    }

    /// <summary>
    /// Stufenstaerke: das Eingriff-Flag entscheidet, ob ein Eingriff stattfindet. Der Float-Wert (abs/tc) wird nur dann
    /// als Staerke verwendet, wenn er im Bereich 0..1 liegt; ein Wert &gt; 1 (z. B. eingestellte Stufe) ergibt volle Staerke.
    /// </summary>
    private static double Strength(float value)
    {
        if (!float.IsFinite(value) || value <= 0) return 1.0;
        return value >= 1 ? 1.0 : value;
    }

    private static bool Plausible01(float v) => float.IsFinite(v) && v >= -0.01f && v <= 1.01f;

    public static int ReadStatus(ReadOnlySpan<byte> graphicsPage) => graphicsPage.Length >= 8 ? ReadInt(graphicsPage, 4) : -1;

    private static int ReadInt(ReadOnlySpan<byte> s, int o) => BinaryPrimitives.ReadInt32LittleEndian(s.Slice(o, 4));
    private static float ReadFloat(ReadOnlySpan<byte> s, int o) => BitConverter.Int32BitsToSingle(ReadInt(s, o));

    private static double MaxOf(ReadOnlySpan<byte> s, int offset)
    {
        var max = double.NegativeInfinity;
        for (var i = 0; i < 4; i++)
        {
            var v = ReadFloat(s, offset + i * 4);
            if (float.IsFinite(v) && v > max) max = v;
        }
        return double.IsFinite(max) ? max : double.NaN;
    }
}

public static class GameProcesses
{
    public static readonly string[] AccProcessNames = { "AC2-Win64-Shipping" };
    public static readonly string[] AcProcessNames = { "acs", "acs_x86" };

    public static bool IsAnyRunning(string[] names)
    {
        foreach (var name in names)
        {
            Process[] list;
            try { list = Process.GetProcessesByName(name); }
            catch { continue; }

            var found = list.Length > 0;
            foreach (var p in list) p.Dispose();
            if (found) return true;
        }
        return false;
    }
}

/// <summary>ACC ueber das dokumentierte Shared Memory (acpmf_physics / acpmf_graphics).</summary>
public sealed class AccSharedMemoryAdapter : ITelemetryAdapter
{
    private const int ReadSize = 800;
    private const int ACC_LIVE = 2;

    private readonly Func<bool> _isRunning;
    private readonly byte[] _physBuf = new byte[ReadSize];
    private readonly byte[] _gfxBuf = new byte[16];
    private MemoryMappedFile? _physFile, _gfxFile;
    private MemoryMappedViewAccessor? _physView, _gfxView;
    private int _lastPacket = int.MinValue;

    public AccSharedMemoryAdapter(Func<bool>? isRunning = null) =>
        _isRunning = isRunning ?? (() => GameProcesses.IsAnyRunning(GameProcesses.AccProcessNames));

    public GameKind Game => GameKind.AssettoCorsaCompetizione;
    public string Name => "Assetto Corsa Competizione (Shared Memory)";

    public bool IsGameRunning() => _isRunning();

    public void Start() => _lastPacket = int.MinValue;

    public void Stop() => CloseMaps();

    public PollResult Poll()
    {
        if (!OperatingSystem.IsWindows()) return PollResult.Failed("Shared Memory ist nur unter Windows verfuegbar.");

        try
        {
            if (_physView == null || _gfxView == null) Open();
        }
        catch (FileNotFoundException)
        {
            CloseMaps();
            return PollResult.Waiting("Shared Memory des Spiels noch nicht verfuegbar.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CloseMaps();
            return PollResult.Failed("Shared Memory nicht lesbar: " + ex.Message);
        }

        try
        {
            var physCount = (int)Math.Min(_physBuf.Length, _physView!.Capacity);
            _physView.ReadArray(0, _physBuf, 0, physCount);
            var gfxCount = (int)Math.Min(_gfxBuf.Length, _gfxView!.Capacity);
            _gfxView.ReadArray(0, _gfxBuf, 0, gfxCount);

            if (!AccPhysicsParser.TryParse(_physBuf.AsSpan(0, physCount), DateTime.UtcNow, Game, out var packetId, out var data) || data == null)
                return PollResult.Waiting("Telemetrieseite noch ohne gueltige Daten.");

            var status = AccPhysicsParser.ReadStatus(_gfxBuf.AsSpan(0, gfxCount));
            data = data with { IsLive = status == ACC_LIVE };

            var isNew = packetId != _lastPacket;
            _lastPacket = packetId;
            return new PollResult(data, isNew, null, data.IsLive ? null : "Spiel nicht live (Menue, Pause oder Replay).");
        }
        catch (Exception ex)
        {
            CloseMaps();
            return PollResult.Failed("Lesefehler Shared Memory: " + ex.Message);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void Open()
    {
        _physFile = MemoryMappedFile.OpenExisting("acpmf_physics", MemoryMappedFileRights.Read);
        _gfxFile = MemoryMappedFile.OpenExisting("acpmf_graphics", MemoryMappedFileRights.Read);
        _physView = _physFile.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        _gfxView = _gfxFile.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
    }

    private void CloseMaps()
    {
        _physView?.Dispose();
        _gfxView?.Dispose();
        _physFile?.Dispose();
        _gfxFile?.Dispose();
        _physView = _gfxView = null;
        _physFile = _gfxFile = null;
    }

    public void Dispose() => CloseMaps();
}
