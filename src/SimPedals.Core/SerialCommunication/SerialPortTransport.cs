using System.IO.Ports;
using System.Text;

namespace SimPedals.Core.SerialCommunication;

/// <summary>Echte COM-Port-Implementierung auf Basis von System.IO.Ports.</summary>
public sealed class SerialPortTransport : ISerialTransport
{
    private readonly SerialPort _port;
    private readonly object _writeLock = new();
    private bool _disposed;

    public SerialPortTransport(string portName, int baudRate)
    {
        PortName = portName;
        _port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
        {
            Encoding = new UTF8Encoding(false),
            NewLine = "\n",
            ReadTimeout = 500,
            WriteTimeout = 250,
            // ESP32-C3 mit nativem USB (CDC) liefert Daten erst, wenn DTR gesetzt ist.
            // RTS bleibt aus, damit kein Reset/Bootloader-Modus ausgeloest wird.
            DtrEnable = true,
            RtsEnable = false,
        };
        _port.DataReceived += OnDataReceived;
        _port.ErrorReceived += OnErrorReceived;
    }

    public string PortName { get; }
    public bool IsOpen => !_disposed && _port.IsOpen;

    public event Action<string>? DataReceived;
    public event Action<Exception>? Faulted;

    public void Open() => _port.Open();

    public void Close()
    {
        try
        {
            if (_port.IsOpen) _port.Close();
        }
        catch
        {
            // beim Schliessen ignorieren (Port evtl. schon weg)
        }
    }

    public void WriteLine(string line)
    {
        lock (_writeLock)
        {
            _port.Write(line + "\n");
        }
    }

    private void OnDataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        try
        {
            var text = _port.ReadExisting();
            if (text.Length > 0) DataReceived?.Invoke(text);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException)
        {
            Faulted?.Invoke(ex);
        }
        catch (Exception ex)
        {
            Faulted?.Invoke(ex);
        }
    }

    private void OnErrorReceived(object sender, SerialErrorReceivedEventArgs e)
    {
        // Frame-/Overrun-Fehler sind bei USB-CDC selten und nicht fatal; Datenwatchdog uebernimmt den Rest.
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _port.DataReceived -= OnDataReceived;
        _port.ErrorReceived -= OnErrorReceived;
        Close();
        try { _port.Dispose(); } catch { /* ignorieren */ }
    }
}

public sealed class SerialPortTransportFactory : ISerialTransportFactory
{
    public IReadOnlyList<string> GetPortNames()
    {
        try
        {
            return SerialPort.GetPortNames()
                .OrderBy(n => n.Length)
                .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public ISerialTransport Create(string portName, int baudRate) => OperatingSystem.IsWindows()
        ? new Win32SerialTransport(portName, baudRate)
        : new SerialPortTransport(portName, baudRate);
}
