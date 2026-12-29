using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SimPedals.Core.SerialCommunication;

/// <summary>
/// COM-Port direkt ueber die Windows-API mit eigenem Lese-Thread.
/// System.IO.Ports meldet empfangene Daten (und schliesst auch blockierende Reads) ueber den .NET-ThreadPool ab;
/// ist dieser ausgelastet, kommen die Pakete erst gebuendelt an. Hier wartet jeder Zugriff auf ein eigenes Ereignis.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Win32SerialTransport : ISerialTransport
{
    private const int BufferSize = 4096;

    private readonly int _baudRate;
    private readonly object _writeLock = new();
    private IntPtr _handle = InvalidHandle;
    private Thread? _reader;
    private Operation? _read;
    private Operation? _write;
    private volatile bool _closing;

    public Win32SerialTransport(string portName, int baudRate)
    {
        PortName = portName;
        _baudRate = baudRate;
    }

    public string PortName { get; }
    public bool IsOpen => !_closing && _handle != InvalidHandle;

    public event Action<string>? DataReceived;
    public event Action<Exception>? Faulted;

    public void Open()
    {
        var handle = CreateFile(@"\\.\" + PortName, GenericRead | GenericWrite, 0, IntPtr.Zero, OpenExisting, FlagOverlapped, IntPtr.Zero);
        if (handle == InvalidHandle) throw Error("Oeffnen");

        try
        {
            var dcb = new Dcb { Length = (uint)Marshal.SizeOf<Dcb>() };
            if (!GetCommState(handle, ref dcb)) throw Error("GetCommState");
            dcb.BaudRate = (uint)_baudRate;
            // fBinary + DTR_CONTROL_ENABLE: ESP32-C3 (CDC) sendet erst mit DTR. RTS bleibt aus (sonst Reset).
            dcb.Flags = 0x0001 | 0x0010;
            dcb.ByteSize = 8;
            dcb.Parity = 0;
            dcb.StopBits = 0;
            if (!SetCommState(handle, ref dcb)) throw Error("SetCommState");

            // Read kehrt zurueck, sobald Bytes da sind, spaetestens nach 100 ms
            var timeouts = new CommTimeouts
            {
                ReadInterval = uint.MaxValue,
                ReadMultiplier = uint.MaxValue,
                ReadConstant = 100,
                WriteConstant = 250,
            };
            if (!SetCommTimeouts(handle, ref timeouts)) throw Error("SetCommTimeouts");
            SetupComm(handle, 16 * BufferSize, BufferSize);
        }
        catch
        {
            CloseHandle(handle);
            throw;
        }

        _handle = handle;
        _read = new Operation();
        _write = new Operation();
        _reader = new Thread(ReadLoop) { Name = "SimPedals-Read " + PortName, IsBackground = true, Priority = ThreadPriority.Highest };
        _reader.Start();
    }

    private void ReadLoop()
    {
        var bytes = new byte[BufferSize];
        var chars = new char[BufferSize + 4];
        var decoder = Encoding.UTF8.GetDecoder();
        var op = _read!;
        try
        {
            while (!_closing)
            {
                var ok = ReadFile(_handle, op.Buffer, BufferSize, IntPtr.Zero, op.Prepare());
                var count = Complete(ok, op, "Lesen");
                if (count == 0 || _closing) continue;

                Marshal.Copy(op.Buffer, bytes, 0, count);
                var length = decoder.GetChars(bytes, 0, count, chars, 0);
                if (length > 0) DataReceived?.Invoke(new string(chars, 0, length));
            }
        }
        catch (Exception ex)
        {
            if (!_closing) Faulted?.Invoke(ex);
        }
    }

    public void WriteLine(string line)
    {
        var data = Encoding.UTF8.GetBytes(line + "\n");
        if (data.Length > BufferSize) throw new ArgumentException("Zeile zu lang", nameof(line));

        lock (_writeLock)
        {
            if (!IsOpen) throw new InvalidOperationException("Port ist geschlossen");
            var op = _write!;
            Marshal.Copy(data, 0, op.Buffer, data.Length);
            var ok = WriteFile(_handle, op.Buffer, data.Length, IntPtr.Zero, op.Prepare());
            if (Complete(ok, op, "Schreiben") != data.Length) throw new TimeoutException("Schreiben: Zeitueberschreitung");
        }
    }

    /// <summary>Wartet auf das Ende eines Zugriffs und liefert die Anzahl Bytes.</summary>
    private int Complete(bool started, Operation op, string action)
    {
        if (!started && Marshal.GetLastWin32Error() != ErrorIoPending) throw Error(action);
        if (!GetOverlappedResult(_handle, op.Overlapped, out var count, true)) throw Error(action);
        return count;
    }

    private static IOException Error(string action) =>
        new($"{action}: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");

    public void Close()
    {
        lock (_writeLock)
        {
            if (_closing || _handle == InvalidHandle) return;
            _closing = true;
        }

        CancelIoEx(_handle, IntPtr.Zero);
        if (_reader != null && _reader != Thread.CurrentThread)
        {
            // erneut abbrechen, falls der Lese-Thread gerade erst einen neuen Zugriff gestartet hat
            while (!_reader.Join(20)) CancelIoEx(_handle, IntPtr.Zero);
        }

        CloseHandle(_handle);
        _handle = InvalidHandle;
        _read?.Dispose();
        _write?.Dispose();
    }

    public void Dispose() => Close();

    /// <summary>Puffer, Ereignis und OVERLAPPED-Struktur fuer jeweils einen laufenden Zugriff.</summary>
    private sealed class Operation : IDisposable
    {
        private readonly ManualResetEvent _done = new(false);

        public IntPtr Buffer { get; } = Marshal.AllocHGlobal(BufferSize);
        public IntPtr Overlapped { get; } = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());

        public IntPtr Prepare()
        {
            _done.Reset();
            Marshal.StructureToPtr(new NativeOverlapped { EventHandle = _done.SafeWaitHandle.DangerousGetHandle() }, Overlapped, false);
            return Overlapped;
        }

        public void Dispose()
        {
            Marshal.FreeHGlobal(Buffer);
            Marshal.FreeHGlobal(Overlapped);
            _done.Dispose();
        }
    }

    // ---- Windows-API -----------------------------------------------------------------------------

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint OpenExisting = 3;
    private const uint FlagOverlapped = 0x40000000;
    private const int ErrorIoPending = 997;
    private static readonly IntPtr InvalidHandle = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct Dcb
    {
        public uint Length;
        public uint BaudRate;
        public uint Flags;
        public ushort Reserved;
        public ushort XonLim;
        public ushort XoffLim;
        public byte ByteSize;
        public byte Parity;
        public byte StopBits;
        public byte XonChar;
        public byte XoffChar;
        public byte ErrorChar;
        public byte EofChar;
        public byte EvtChar;
        public ushort Reserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CommTimeouts
    {
        public uint ReadInterval;
        public uint ReadMultiplier;
        public uint ReadConstant;
        public uint WriteMultiplier;
        public uint WriteConstant;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetCommState(IntPtr handle, ref Dcb dcb);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetCommState(IntPtr handle, ref Dcb dcb);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetCommTimeouts(IntPtr handle, ref CommTimeouts timeouts);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetupComm(IntPtr handle, int inQueue, int outQueue);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(IntPtr handle, IntPtr buffer, int count, IntPtr read, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(IntPtr handle, IntPtr buffer, int count, IntPtr written, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(IntPtr handle, IntPtr overlapped, out int count, bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(IntPtr handle, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
