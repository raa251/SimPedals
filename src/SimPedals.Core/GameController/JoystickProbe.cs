using System.Runtime.InteropServices;

namespace SimPedals.Core.GameController;

public sealed record JoystickReading(bool Found, string Message, string DeviceName, double?[] Axes)
{
    /// <summary>Reihenfolge: X, Y, Z, R, U, V (jeweils 0..1).</summary>
    public static readonly JoystickReading None = new(false, "", "", new double?[6]);
}

/// <summary>
/// Liest das virtuelle Geraet ueber die Windows-Multimedia-Joystick-API (winmm, joyGetPosEx) zurueck.
/// So laesst sich pruefen, dass Windows - und damit Spiele - die Achsen tatsaechlich sehen.
/// </summary>
public static class JoystickProbe
{
    private const int JOYERR_NOERROR = 0;
    private const uint JOY_RETURNX = 0x1, JOY_RETURNY = 0x2, JOY_RETURNZ = 0x4, JOY_RETURNR = 0x8, JOY_RETURNU = 0x10, JOY_RETURNV = 0x20;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct JOYCAPS
    {
        public ushort wMid;
        public ushort wPid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
        public uint wXmin, wXmax, wYmin, wYmax, wZmin, wZmax;
        public uint wNumButtons, wPeriodMin, wPeriodMax;
        public uint wRmin, wRmax, wUmin, wUmax, wVmin, wVmax;
        public uint wCaps, wMaxAxes, wNumAxes, wMaxButtons;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szRegKey;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szOEMVxD;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOYINFOEX
    {
        public uint dwSize, dwFlags, dwXpos, dwYpos, dwZpos, dwRpos, dwUpos, dwVpos, dwButtons, dwButtonNumber, dwPOV, dwReserved1, dwReserved2;
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern uint joyGetNumDevs();

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int joyGetDevCaps(UIntPtr uJoyID, ref JOYCAPS pjc, int cbjc);

    [DllImport("winmm.dll")]
    private static extern int joyGetPosEx(uint uJoyID, ref JOYINFOEX pji);

    /// <summary>Sucht das erste Geraet, dessen Name <paramref name="nameContains"/> enthaelt, und liest die Achsen.</summary>
    public static JoystickReading Read(string nameContains = "vJoy")
    {
        if (!OperatingSystem.IsWindows()) return new JoystickReading(false, "Nur unter Windows verfuegbar.", "", new double?[6]);

        try
        {
            var count = joyGetNumDevs();
            for (uint id = 0; id < count; id++)
            {
                var caps = new JOYCAPS();
                if (joyGetDevCaps((UIntPtr)id, ref caps, Marshal.SizeOf<JOYCAPS>()) != JOYERR_NOERROR) continue;
                if (caps.szPname == null || !caps.szPname.Contains(nameContains, StringComparison.OrdinalIgnoreCase)) continue;

                var info = new JOYINFOEX
                {
                    dwSize = (uint)Marshal.SizeOf<JOYINFOEX>(),
                    dwFlags = JOY_RETURNX | JOY_RETURNY | JOY_RETURNZ | JOY_RETURNR | JOY_RETURNU | JOY_RETURNV,
                };
                if (joyGetPosEx(id, ref info) != JOYERR_NOERROR) continue;

                var axes = new double?[]
                {
                    Norm(info.dwXpos, caps.wXmin, caps.wXmax),
                    Norm(info.dwYpos, caps.wYmin, caps.wYmax),
                    Norm(info.dwZpos, caps.wZmin, caps.wZmax),
                    Norm(info.dwRpos, caps.wRmin, caps.wRmax),
                    Norm(info.dwUpos, caps.wUmin, caps.wUmax),
                    Norm(info.dwVpos, caps.wVmin, caps.wVmax),
                };
                return new JoystickReading(true, "Von Windows erkannt.", caps.szPname, axes);
            }
            return new JoystickReading(false, $"Kein Windows-Spielgeraet mit \"{nameContains}\" gefunden.", "", new double?[6]);
        }
        catch (Exception ex)
        {
            return new JoystickReading(false, "Abfrage fehlgeschlagen: " + ex.Message, "", new double?[6]);
        }
    }

    private static double? Norm(uint value, uint min, uint max)
    {
        if (max <= min) return null;
        return Math.Clamp((value - (double)min) / (max - min), 0, 1);
    }
}
