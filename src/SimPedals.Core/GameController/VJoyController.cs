using System.Reflection;
using System.Runtime.InteropServices;

namespace SimPedals.Core.GameController;

/// <summary>
/// P/Invoke auf vJoyInterface.dll (C-API des vJoy-SDK, cdecl). Verwendet werden ausschliesslich die
/// dokumentierten Funktionen: vJoyEnabled, GetVJDStatus, AcquireVJD, RelinquishVJD, ResetVJD,
/// GetVJDAxisExist, GetVJDAxisMax, SetAxis.
/// </summary>
internal static class VJoyNative
{
    private const string Dll = "vJoyInterface";

    static VJoyNative()
    {
        NativeLibrary.SetDllImportResolver(typeof(VJoyNative).Assembly, Resolve);
    }

    // VjdStat: 0 = OWN, 1 = FREE, 2 = BUSY, 3 = MISS, 4 = UNKN
    public const int StatOwn = 0, StatFree = 1, StatBusy = 2, StatMiss = 3;

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool vJoyEnabled();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetVJDStatus(uint rID);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AcquireVJD(uint rID);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void RelinquishVJD(uint rID);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ResetVJD(uint rID);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetVJDAxisExist(uint rID, uint axis);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetVJDAxisMax(uint rID, uint axis, ref int max);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetAxis(int value, uint rID, uint axis);

    /// <summary>Sucht vJoyInterface.dll neben der Anwendung und in den Standard-Installationsordnern von vJoy.</summary>
    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (!name.Equals(Dll, StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;

        foreach (var candidate in Candidates())
        {
            if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out var handle)) return handle;
        }
        return IntPtr.Zero; // Standard-Suche
    }

    private static IEnumerable<string> Candidates()
    {
        var env = Environment.GetEnvironmentVariable("VJOY_DLL");
        if (!string.IsNullOrWhiteSpace(env)) yield return env;

        yield return Path.Combine(AppContext.BaseDirectory, "vJoyInterface.dll");

        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrEmpty(pf))
        {
            yield return Path.Combine(pf, "vJoy", "x64", "vJoyInterface.dll");
            yield return Path.Combine(pf, "vJoy", "vJoyInterface.dll");
        }
    }
}

/// <summary>Virtueller Gamecontroller ueber vJoy (Gas=X, Bremse=Y, Kupplung=Z, konfigurierbar).</summary>
public sealed class VJoyController : IGameController
{
    private const int MaxConsecutiveFailures = 20;

    private ControllerMapping _mapping = new();
    private uint _id;
    private bool _acquired;
    private int _maxGas = 32767, _maxBrake = 32767, _maxClutch = 32767;
    private bool _clutchWritten;
    private int _failures;

    public string BackendName => "vJoy";
    public ControllerStatus Status { get; private set; } = ControllerStatus.NotConnected;
    public string StatusMessage { get; private set; } = "Nicht verbunden";
    public AxisFrame LastFrame { get; private set; }

    public bool Connect(ControllerMapping mapping)
    {
        Disconnect();
        _mapping = mapping.Clone();
        _id = (uint)_mapping.DeviceId;
        _failures = 0;
        _clutchWritten = false;

        if (!OperatingSystem.IsWindows()) return Fail(ControllerStatus.NotInstalled, "vJoy ist nur unter Windows verfuegbar.");
        if (!_mapping.IsValid) return Fail(ControllerStatus.Error, "Ungueltige Achsenzuordnung (jede Achse nur einmal, Geraet 1..16).");

        try
        {
            if (!VJoyNative.vJoyEnabled())
                return Fail(ControllerStatus.NotInstalled, "vJoy-Treiber nicht installiert oder nicht aktiviert.");

            var stat = VJoyNative.GetVJDStatus(_id);
            switch (stat)
            {
                case VJoyNative.StatMiss:
                    return Fail(ControllerStatus.DeviceMissing, $"vJoy-Geraet {_id} ist nicht konfiguriert (vJoyConf: Geraet anlegen, Achsen X/Y/Z aktivieren).");
                case VJoyNative.StatBusy:
                    return Fail(ControllerStatus.DeviceBusy, $"vJoy-Geraet {_id} wird von einer anderen Anwendung verwendet.");
                case VJoyNative.StatFree:
                    if (!VJoyNative.AcquireVJD(_id)) return Fail(ControllerStatus.DeviceBusy, $"vJoy-Geraet {_id} konnte nicht belegt werden.");
                    _acquired = true;
                    break;
                case VJoyNative.StatOwn:
                    _acquired = true;
                    break;
                default:
                    return Fail(ControllerStatus.Error, $"vJoy-Geraet {_id}: unbekannter Status ({stat}).");
            }

            if (!CheckAxis(_mapping.Gas, "Gas", out _maxGas) ||
                !CheckAxis(_mapping.Brake, "Bremse", out _maxBrake) ||
                !CheckAxis(_mapping.Clutch, "Kupplung", out _maxClutch))
            {
                ReleaseDevice();
                return false;
            }

            VJoyNative.ResetVJD(_id);
            Status = ControllerStatus.Ready;
            StatusMessage = $"vJoy-Geraet {_id} bereit";
            return true;
        }
        catch (DllNotFoundException)
        {
            return Fail(ControllerStatus.NotInstalled, "vJoyInterface.dll nicht gefunden. vJoy installieren oder Pfad ueber VJOY_DLL setzen.");
        }
        catch (BadImageFormatException)
        {
            return Fail(ControllerStatus.Error, "vJoyInterface.dll hat die falsche Architektur (64-Bit erforderlich).");
        }
        catch (EntryPointNotFoundException ex)
        {
            return Fail(ControllerStatus.Error, "Die installierte vJoy-Version bietet die erwartete API nicht: " + ex.Message);
        }
        catch (Exception ex)
        {
            return Fail(ControllerStatus.Error, "vJoy-Fehler: " + ex.Message);
        }
    }

    public void Disconnect()
    {
        if (_acquired) ReleaseDevice();
        Status = ControllerStatus.NotConnected;
        StatusMessage = "Nicht verbunden";
    }

    public void Update(AxisFrame frame)
    {
        if (Status != ControllerStatus.Ready) return;
        LastFrame = frame;

        try
        {
            var ok = VJoyNative.SetAxis(Scale(frame.Gas, _maxGas), _id, (uint)_mapping.Gas);
            ok &= VJoyNative.SetAxis(Scale(frame.Brake, _maxBrake), _id, (uint)_mapping.Brake);

            if (frame.Clutch is { } clutch)
            {
                ok &= VJoyNative.SetAxis(Scale(clutch, _maxClutch), _id, (uint)_mapping.Clutch);
                _clutchWritten = true;
            }
            else if (_clutchWritten)
            {
                // Kupplung wurde abgezogen: einmal auf 0 setzen, danach Achse nicht mehr beschreiben
                ok &= VJoyNative.SetAxis(0, _id, (uint)_mapping.Clutch);
                _clutchWritten = false;
            }

            if (ok) _failures = 0;
            else if (++_failures >= MaxConsecutiveFailures)
            {
                Status = ControllerStatus.Error;
                StatusMessage = "vJoy-Achsen koennen nicht geschrieben werden (Geraet getrennt?).";
            }
        }
        catch (Exception ex)
        {
            Status = ControllerStatus.Error;
            StatusMessage = "vJoy-Fehler: " + ex.Message;
        }
    }

    public void Dispose() => Disconnect();

    private bool CheckAxis(ControllerAxis axis, string pedal, out int max)
    {
        max = 32767;
        if (!VJoyNative.GetVJDAxisExist(_id, (uint)axis))
        {
            Status = ControllerStatus.Error;
            StatusMessage = $"Achse {axis} ({pedal}) ist am vJoy-Geraet {_id} nicht aktiviert (vJoyConf).";
            return false;
        }

        var m = 0;
        if (VJoyNative.GetVJDAxisMax(_id, (uint)axis, ref m) && m > 0) max = m;
        return true;
    }

    private void ReleaseDevice()
    {
        try { if (OperatingSystem.IsWindows()) VJoyNative.RelinquishVJD(_id); }
        catch { /* ignorieren */ }
        _acquired = false;
    }

    private bool Fail(ControllerStatus status, string message)
    {
        Status = status;
        StatusMessage = message;
        return false;
    }

    private static int Scale(double value, int max)
    {
        var v = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
        return (int)Math.Round(v * max);
    }
}
