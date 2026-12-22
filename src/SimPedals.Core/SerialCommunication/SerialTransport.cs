namespace SimPedals.Core.SerialCommunication;

/// <summary>Abstraktion der seriellen Schnittstelle (austauschbar fuer Tests).</summary>
public interface ISerialTransport : IDisposable
{
    string PortName { get; }
    bool IsOpen { get; }

    /// <summary>Empfangener Text (beliebige Stuecke, nicht zeilenweise). Wird auf einem Hintergrundthread ausgeloest.</summary>
    event Action<string>? DataReceived;

    /// <summary>Unerwarteter Fehler (z. B. USB abgezogen).</summary>
    event Action<Exception>? Faulted;

    void Open();
    void Close();

    /// <summary>Sendet eine Zeile (der Zeilenumbruch wird angehaengt).</summary>
    void WriteLine(string line);
}

public interface ISerialTransportFactory
{
    IReadOnlyList<string> GetPortNames();
    ISerialTransport Create(string portName, int baudRate);
}
