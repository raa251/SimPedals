using System.Globalization;
using SimPedals.Core.Scope;
using Xunit;

namespace SimPedals.Tests;

public class ScopeTests
{
    private static readonly ScopeFlags Ok = new(Connected: true, Hx711Ready: true, Hx711Slow: false, TelemetryReceiving: false);

    private static float[] Values(double gas = 0, double age = 5)
    {
        var v = new float[ScopeSignals.Count];
        Array.Fill(v, float.NaN);
        v[(int)ScopeSignal.GasCalibrated] = (float)gas;
        v[(int)ScopeSignal.DataAge] = (float)age;
        return v;
    }

    [Fact]
    public void SignalTableMatchesEnumOrder()
    {
        Assert.Equal(ScopeSignals.Count, ScopeSignals.All.Count);
        for (var i = 0; i < ScopeSignals.Count; i++) Assert.Equal((ScopeSignal)i, ScopeSignals.All[i].Signal);
    }

    [Fact]
    public void CaptureStaysUnchangedWhileRecordingContinues()
    {
        var r = new ScopeRecorder();
        for (var i = 0; i < 100; i++) r.Add(i * 0.01, Values(i), Ok);
        var held = r.Capture();
        for (var i = 100; i < 300; i++) r.Add(i * 0.01, Values(i), Ok);

        Assert.Equal(100, held.Count);
        Assert.Equal(99f, held.ValueAt(ScopeSignal.GasCalibrated, 99));
        Assert.Equal(300, r.Capture().Count);
    }

    [Fact]
    public void RateIsLimited()
    {
        var r = new ScopeRecorder();
        for (var i = 0; i < 1000; i++) r.Add(i * 0.001, Values(), Ok);
        Assert.InRange(r.Capture().Count, 150, 250);
    }

    [Fact]
    public void OldDataAndEventsFallOutOfTheBuffer()
    {
        var r = new ScopeRecorder(historyMinutes: 1);
        r.AddMarker(0);
        for (var i = 0; i < 100_000; i++) r.Add(i * 0.01, Values(), Ok);
        var d = r.Capture();

        Assert.InRange(d.LastTime - d.FirstTime, 60, 60 + ScopeChunk_Seconds);
        Assert.Empty(d.Events);
    }

    private const double ScopeChunk_Seconds = 2048 * 0.01;

    [Fact]
    public void DecimationKeepsShortPeaks()
    {
        var r = new ScopeRecorder();
        for (var i = 0; i < 6000; i++) r.Add(i * 0.01, Values(i == 3333 ? 90 : 10), Ok);
        var columns = new ScopeColumn[100];
        r.Capture().Decimate(ScopeSignal.GasCalibrated, 0, 60, columns);

        Assert.Equal(90f, columns.Max(c => c.Max));
        Assert.Single(columns, c => c.Max > 50);
    }

    [Fact]
    public void StatisticsAndLookup()
    {
        var r = new ScopeRecorder();
        foreach (var (t, v) in new[] { (0.0, 2.0), (0.1, 4.0), (0.2, 6.0), (0.3, 100.0) }) r.Add(t, Values(v), Ok);
        var d = r.Capture();
        var s = d.Statistics(ScopeSignal.GasCalibrated, 0, 0.2);

        Assert.Equal(3, s.Count);
        Assert.Equal(4, s.Average, 6);
        Assert.Equal(4, s.PeakToPeak, 6);
        Assert.Equal(Math.Sqrt(8.0 / 3), s.StdDev, 6);
        Assert.Equal(1, d.IndexAt(0.15));
        Assert.Equal(-1, d.IndexAt(-1));
        Assert.Equal(0, d.Statistics(ScopeSignal.MotorGas, 0, 1).Count);
    }

    [Fact]
    public void SpikeIsReportedButNormalPedalMovementIsNot()
    {
        var r = new ScopeRecorder();
        double[] pedal = { 0, 0, 30, 60, 90, 90, 90, 10, 90, 90, 0, 0 };
        for (var i = 0; i < pedal.Length; i++) r.Add(i * 0.02, Values(pedal[i]), Ok);

        var spike = Assert.Single(r.Capture().Events);
        Assert.Equal(ScopeEventKind.Spike, spike.Kind);
        Assert.Equal(ScopeSignal.GasCalibrated, spike.Signal);
        Assert.Equal(7 * 0.02, spike.Time, 6);
    }

    [Fact]
    public void ConnectionAndGapEvents()
    {
        var r = new ScopeRecorder();
        r.Add(0.00, Values(), Ok);
        r.Add(0.10, Values(age: 150), Ok);
        r.Add(0.11, Values(age: 160), Ok);
        r.Add(0.20, Values(), Ok with { Connected = false });
        r.Add(0.30, Values(), Ok);

        Assert.Equal(new[] { ScopeEventKind.DataGap, ScopeEventKind.ConnectionLost, ScopeEventKind.ConnectionRestored },
            r.Capture().Events.Select(e => e.Kind));
    }

    [Fact]
    public void TriggerCapturesTwoSecondsAfterTheFault()
    {
        var r = new ScopeRecorder { TriggerArmed = true };
        for (var i = 0; i < 500; i++) r.Add(i * 0.01, Values(), i < 100 ? Ok : Ok with { Connected = false });

        Assert.True(r.TryTakeTriggered(out var data, out var trigger));
        Assert.Equal(ScopeEventKind.ConnectionLost, trigger.Kind);
        Assert.Equal(3.0, data.LastTime, 2);
        Assert.False(r.TriggerArmed);
        Assert.False(r.TryTakeTriggered(out _, out _));
    }

    [Theory]
    [InlineData("de-AT")]
    [InlineData("en-US")]
    public void CsvRoundTrip(string cultureName)
    {
        var r = new ScopeRecorder();
        for (var i = 0; i < 50; i++) r.Add(i * 0.01, Values(i + 0.5), Ok);
        r.AddMarker(0.2);
        var original = r.Capture();

        var text = new StringWriter();
        ScopeCsv.Write(text, original, 0, 1, CultureInfo.GetCultureInfo(cultureName));
        var loaded = ScopeCsv.Read(new StringReader(text.ToString() + "kaputte;Zeile\n"));

        Assert.Equal(50, loaded.Count);
        Assert.Equal(10.5f, loaded.ValueAt(ScopeSignal.GasCalibrated, 10));
        Assert.True(float.IsNaN(loaded.ValueAt(ScopeSignal.MotorGas, 0)));
        Assert.Equal(ScopeEventKind.Marker, Assert.Single(loaded.Events).Kind);
    }

    [Fact]
    public void CsvRejectsForeignFiles() =>
        Assert.Throws<FormatException>(() => ScopeCsv.Read(new StringReader("a;b\n1;2\n")));

    [Fact]
    public void ZoomKeepsTheAnchorInPlace()
    {
        var v = new ScopeViewport { Duration = 10, End = 100 };
        v.Zoom(0.5, 92);
        Assert.Equal(5, v.Duration, 6);
        Assert.Equal(92, v.Start + 0.2 * v.Duration, 6);

        v.Pan(1000);
        v.Constrain(0, 100);
        Assert.Equal(100, v.End, 6);
        Assert.Equal(2, ScopeViewport.GridStep(10, 8), 6);
    }
}

public class ScopeAppCoreTests
{
    [Fact]
    public void AppCoreRecordsWithoutAnyUserInterface()
    {
        var root = Path.Combine(Path.GetTempPath(), "simpedals-scope-" + Guid.NewGuid().ToString("N"));
        var factory = new FakeFactory();
        factory.Ports["COM3"] = new FakeTransport("COM3") { RespondToPing = true };
        try
        {
            using var core = new SimPedals.Core.Services.AppCore(
                new SimPedals.Core.Settings.AppPaths(root), factory,
                Array.Empty<SimPedals.Core.Telemetry.ITelemetryAdapter>(),
                _ => new SimPedals.Core.GameController.NullController());
            core.Start();

            var until = DateTime.UtcNow.AddSeconds(8);
            var found = false;
            while (!found && DateTime.UtcNow < until)
            {
                Thread.Sleep(50);
                var d = core.Scope.Capture();
                found = d.Count > 20 && d.ValueAt(ScopeSignal.GasRaw, d.Count - 1) == 2000;
            }
            Assert.True(found, "keine Aufzeichnung");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* egal */ }
        }
    }
}
