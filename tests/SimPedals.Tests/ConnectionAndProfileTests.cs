using SimPedals.Core.Models;
using SimPedals.Core.Profiles;
using SimPedals.Core.SerialCommunication;
using SimPedals.Core.Settings;
using SimPedals.Core.Telemetry;
using Xunit;

namespace SimPedals.Tests;

internal sealed class FakeTransport : ISerialTransport
{
    private readonly object _lock = new();
    private Timer? _stream;

    public FakeTransport(string port) => PortName = port;

    public string PortName { get; }
    public bool IsOpen { get; private set; }
    public bool ThrowOnOpen { get; set; }
    public bool RespondToPing { get; set; }
    public bool ThrowOnWrite { get; set; }
    public string StreamLine { get; set; } = "{\"type\":\"telemetry\",\"gasRaw\":2000,\"brakeRaw\":5000,\"clutchPresent\":false,\"hx711Ready\":true}";
    public List<string> Sent { get; } = new();

    public event Action<string>? DataReceived;
    public event Action<Exception>? Faulted;

    public void Open()
    {
        if (ThrowOnOpen) throw new UnauthorizedAccessException("Port belegt");
        IsOpen = true;
    }

    public void Close() => IsOpen = false;

    public void WriteLine(string line)
    {
        if (ThrowOnWrite) throw new IOException("USB weg");
        lock (_lock) Sent.Add(line);
        if (RespondToPing && line.Contains("ping")) StartStreaming();
    }

    public void StartStreaming()
    {
        _stream ??= new Timer(_ => Feed(StreamLine + "\n"), null, 0, 10);
    }

    public void StopStreaming()
    {
        _stream?.Dispose();
        _stream = null;
    }

    public void Feed(string text) => DataReceived?.Invoke(text);
    public void Fault() => Faulted?.Invoke(new IOException("kaputt"));

    public string[] SentSnapshot()
    {
        lock (_lock) return Sent.ToArray();
    }

    public void Dispose()
    {
        StopStreaming();
        IsOpen = false;
    }
}

internal sealed class FakeFactory : ISerialTransportFactory
{
    public Dictionary<string, FakeTransport> Ports { get; } = new();
    public List<string> Created { get; } = new();

    public IReadOnlyList<string> GetPortNames() => Ports.Keys.ToList();

    public ISerialTransport Create(string portName, int baudRate)
    {
        Created.Add(portName);
        return Ports[portName];
    }
}

public class DeviceConnectionTests
{
    private static DeviceConnectionOptions FastOptions() => new()
    {
        KeepAliveInterval = TimeSpan.FromMilliseconds(20),
        DataTimeout = TimeSpan.FromMilliseconds(400),
        ProbeTimeout = TimeSpan.FromMilliseconds(250),
        RetryDelay = TimeSpan.FromMilliseconds(80),
    };

    private static bool WaitFor(Func<bool> condition, int timeoutMs = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < until)
        {
            if (condition()) return true;
            Thread.Sleep(10);
        }
        return condition();
    }

    [Fact]
    public void AutoDetectSkipsDeadPortsAndConnectsToTheEsp32()
    {
        var factory = new FakeFactory();
        factory.Ports["COM1"] = new FakeTransport("COM1") { ThrowOnOpen = true };
        factory.Ports["COM2"] = new FakeTransport("COM2");               // antwortet nie
        factory.Ports["COM3"] = new FakeTransport("COM3") { RespondToPing = true };

        using var c = new DeviceConnection(factory, null, FastOptions());
        c.Start();
        Assert.True(WaitFor(() => c.State == ConnectionState.Connected), "nicht verbunden");
        Assert.Equal("COM3", c.ConnectedPort);
        Assert.True(WaitFor(() => c.LatestTelemetry != null));
        Assert.Equal(2000, c.LatestTelemetry!.GasRaw);
        Assert.True(WaitFor(() => c.TelemetryRateHz > 10, 3000), $"Rate {c.TelemetryRateHz}");
    }

    [Fact]
    public void KeepAliveSendsMotorCommandsAndGetConfigOnConnect()
    {
        var factory = new FakeFactory();
        var t = new FakeTransport("COM7") { RespondToPing = true };
        factory.Ports["COM7"] = t;
        using var c = new DeviceConnection(factory, null, FastOptions());
        c.Start();
        Assert.True(WaitFor(() => c.IsConnected));
        c.SetMotors(10, 20, 30);
        Assert.True(WaitFor(() => t.SentSnapshot().Any(s => s == "{\"cmd\":\"motors\",\"brake\":10,\"gas\":20,\"clutch\":30}")));
        Assert.Contains("{\"cmd\":\"getConfig\"}", t.SentSnapshot());
        var count = t.SentSnapshot().Count(s => s.Contains("\"cmd\":\"motors\""));
        Assert.True(WaitFor(() => t.SentSnapshot().Count(s => s.Contains("\"cmd\":\"motors\"")) > count + 2), "Keepalive fehlt");
    }

    [Fact]
    public void SilenceMeansLostMotorsOffAndAutomaticReconnect()
    {
        var factory = new FakeFactory();
        var t = new FakeTransport("COM4") { RespondToPing = true };
        factory.Ports["COM4"] = t;
        using var c = new DeviceConnection(factory, null, FastOptions());
        c.Start();
        Assert.True(WaitFor(() => c.IsConnected));
        c.SetMotors(100, 100, 100);

        t.StopStreaming();               // ESP32 verstummt (z. B. USB abgezogen)
        t.RespondToPing = false;
        Assert.True(WaitFor(() => c.State != ConnectionState.Connected), "Verlust nicht erkannt");
        Assert.Null(c.LatestTelemetry);

        // Motoren aus: letzter gesendeter Motorbefehl ist 0/0/0 + stop
        Assert.True(WaitFor(() => t.SentSnapshot().Contains("{\"cmd\":\"stop\"}")));
        var motorLines = t.SentSnapshot().Where(s => s.Contains("\"cmd\":\"motors\"")).ToArray();
        Assert.Equal("{\"cmd\":\"motors\",\"brake\":0,\"gas\":0,\"clutch\":0}", motorLines[^1]);

        // Gerat kommt zurueck -> automatisch wieder verbunden
        t.RespondToPing = true;
        Assert.True(WaitFor(() => c.State == ConnectionState.Connected, 8000), "keine Wiederverbindung");
    }

    [Fact]
    public void MotorsAreForcedToZeroWhileNotConnected()
    {
        var factory = new FakeFactory();
        using var c = new DeviceConnection(factory, null, FastOptions());
        c.SetMotors(255, 255, 255);   // nicht verbunden
        var t = new FakeTransport("COM9") { RespondToPing = true };
        factory.Ports["COM9"] = t;
        c.Start();
        Assert.True(WaitFor(() => c.IsConnected));
        Assert.True(WaitFor(() => t.SentSnapshot().Any(s => s.Contains("\"cmd\":\"motors\""))));
        Assert.All(t.SentSnapshot().Where(s => s.Contains("\"cmd\":\"motors\"")), s => Assert.Equal("{\"cmd\":\"motors\",\"brake\":0,\"gas\":0,\"clutch\":0}", s));
    }

    [Fact]
    public void GarbageBetweenValidLinesDoesNotBreakTheConnection()
    {
        var factory = new FakeFactory();
        var t = new FakeTransport("COM5") { RespondToPing = true };
        factory.Ports["COM5"] = t;
        using var c = new DeviceConnection(factory, null, FastOptions());
        c.Start();
        Assert.True(WaitFor(() => c.IsConnected));

        t.Feed("{\"type\":\"telemetry\",\"gasRaw\":1\n{{{{\n\u0000\u0001garbage\n{\"type\":\"telemetry\"}\n\"\"\n");
        t.Feed(new string('x', 20000) + "\n");
        Assert.True(WaitFor(() => c.ParseErrors >= 3));
        Thread.Sleep(150);
        Assert.True(c.IsConnected);
        Assert.NotNull(c.LatestTelemetry);
    }

    [Fact]
    public void ConfigRequestResponseRaisesEvent()
    {
        var factory = new FakeFactory();
        var t = new FakeTransport("COM6") { RespondToPing = true };
        factory.Ports["COM6"] = t;
        using var c = new DeviceConnection(factory, null, FastOptions());
        DeviceConfig? received = null;
        c.ConfigReceived += cfg => received = cfg;
        c.Start();
        Assert.True(WaitFor(() => c.IsConnected));
        t.Feed("{\"type\":\"config\",\"gasMin\":10,\"gasMax\":900,\"brakeMin\":0,\"brakeMax\":5000}\n");
        Assert.True(WaitFor(() => received != null));
        Assert.Equal(900, received!.GasMax);
    }

    [Fact]
    public void WriteFailureCausesLossNotException()
    {
        var factory = new FakeFactory();
        var t = new FakeTransport("COM8") { RespondToPing = true };
        factory.Ports["COM8"] = t;
        using var c = new DeviceConnection(factory, null, FastOptions());
        c.Start();
        Assert.True(WaitFor(() => c.IsConnected));
        t.ThrowOnWrite = true;
        Assert.True(WaitFor(() => c.State != ConnectionState.Connected));
    }

    [Fact]
    public void ManualModeDoesNotConnectUntilRequested()
    {
        var factory = new FakeFactory();
        factory.Ports["COM2"] = new FakeTransport("COM2") { RespondToPing = true };
        var o = FastOptions();
        o.AutoConnect = false;
        using var c = new DeviceConnection(factory, null, o);
        c.Start();
        Thread.Sleep(300);
        Assert.Equal(ConnectionState.Disconnected, c.State);
        Assert.Empty(factory.Created);
        c.ConnectNow();
        Assert.True(WaitFor(() => c.IsConnected));
        c.Disconnect();
        Assert.True(WaitFor(() => c.State == ConnectionState.Disconnected));
    }
}

public class ProfileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "simpedals-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* ignorieren */ }
    }

    private ProfileManager Manager()
    {
        var m = new ProfileManager(Path.Combine(_dir, "profiles"));
        m.Load(null);
        return m;
    }

    [Fact]
    public void DefaultProfilesAreSeeded()
    {
        var m = Manager();
        Assert.Equal(4, m.Profiles.Count);
        Assert.NotNull(m.Find("ACC GT3"));
        Assert.Equal(GameKind.AssettoCorsaCompetizione, m.FindForGame(GameKind.AssettoCorsaCompetizione)!.AutoSelectGame);
    }

    [Fact]
    public void CreateRenameCopyDeleteAndPersist()
    {
        var m = Manager();
        var p = m.Create("Test");
        p.Gas.RawMin = 123;
        m.Activate("Test");
        m.MarkDirty();
        m.SaveActiveIfDirty();

        var copy = m.Copy("Test");
        Assert.Equal("Test Kopie", copy.Name);
        Assert.Equal(123, copy.Gas.RawMin, 6);
        Assert.True(m.Rename("Test Kopie", "Zweitprofil"));
        Assert.False(m.Rename("Zweitprofil", "Test"));    // Name schon vergeben

        var reloaded = new ProfileManager(Path.Combine(_dir, "profiles"));
        reloaded.Load("Test");
        Assert.Equal("Test", reloaded.Active.Name);
        Assert.Equal(123, reloaded.Active.Gas.RawMin, 6);
        Assert.NotNull(reloaded.Find("Zweitprofil"));

        Assert.True(m.Delete("Zweitprofil"));
        Assert.Null(m.Find("Zweitprofil"));
    }

    [Fact]
    public void LastProfileCannotBeDeleted()
    {
        var m = Manager();
        foreach (var p in m.Profiles.Skip(1).ToArray()) Assert.True(m.Delete(p.Name));
        Assert.False(m.Delete(m.Profiles[0].Name));
        Assert.Single(m.Profiles);
    }

    [Fact]
    public void ExportImportRoundTripAndInvalidImportIsRejected()
    {
        var m = Manager();
        var p = m.Find("ACC GT3")!;
        p.Gas.Curve = new[] { new CurvePoint(0.5, 0.3) };
        p.Haptics.Brake.FrequencyHz = 17;
        var file = Path.Combine(_dir, "export.json");
        m.Export("ACC GT3", file);

        var imported = m.Import(file, out var error);
        Assert.True(imported != null, error);
        Assert.Equal("ACC GT3 2", imported!.Name);
        Assert.Equal(0.3, imported.Gas.Curve[0].Y, 6);
        Assert.Equal(17, imported.Haptics.Brake.FrequencyHz, 6);

        var bad = Path.Combine(_dir, "bad.json");
        File.WriteAllText(bad, "{ not json");
        Assert.Null(m.Import(bad, out error));
        Assert.NotNull(error);

        var invalid = Path.Combine(_dir, "invalid.json");
        File.WriteAllText(invalid, "{\"name\":\"X\",\"gas\":{\"rawMin\":5,\"rawMax\":5}}");
        Assert.Null(m.Import(invalid, out error));
        Assert.NotNull(error);
    }

    [Fact]
    public void CorruptProfileFileDoesNotPreventStart()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "profiles"));
        File.WriteAllText(Path.Combine(_dir, "profiles", "kaputt.json"), "{{{{");
        var m = new ProfileManager(Path.Combine(_dir, "profiles"));
        m.Load(null);
        Assert.NotEmpty(m.Profiles);
    }

    [Fact]
    public void FileNamesAreSanitized() =>
        Assert.Equal("a_b_c", ProfileManager.SanitizeFileName("a/b\\c"));

    [Fact]
    public void SettingsStoreRecoversFromCorruptFile()
    {
        var path = Path.Combine(_dir, "settings.json");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(path, "][");
        var s = JsonStore.LoadOrDefault(path, () => new AppSettings());
        Assert.Equal(115200, s.BaudRate);
        Assert.True(File.Exists(path + ".bad"));

        s.PortName = "COM12";
        JsonStore.Save(path, s);
        Assert.Equal("COM12", JsonStore.LoadOrDefault(path, () => new AppSettings()).PortName);
    }
}
