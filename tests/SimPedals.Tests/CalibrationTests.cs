using SimPedals.Core.Calibration;
using SimPedals.Core.Models;
using SimPedals.Core.SerialCommunication;
using Xunit;

namespace SimPedals.Tests;

public class PedalProcessorTests
{
    private static PedalCalibration Linear() => new() { RawMin = 0, RawMax = 1000, DeadzoneStart = 0, DeadzoneEnd = 0, Saturation = 1, Sensitivity = 1 };

    [Theory]
    [InlineData(0, 0)]
    [InlineData(250, 0.25)]
    [InlineData(500, 0.5)]
    [InlineData(1000, 1)]
    [InlineData(-300, 0)]    // unter Min
    [InlineData(5000, 1)]    // ueber Max
    public void LinearMapping(double raw, double expected) =>
        Assert.Equal(expected, PedalProcessor.Apply(Linear(), raw), 6);

    [Fact]
    public void InvertFlipsTheAxis()
    {
        var c = Linear();
        c.Invert = true;
        Assert.Equal(1, PedalProcessor.Apply(c, 0), 6);
        Assert.Equal(0, PedalProcessor.Apply(c, 1000), 6);
    }

    [Fact]
    public void WorksWhenMinIsGreaterThanMax()
    {
        var c = new PedalCalibration { RawMin = 3800, RawMax = 300, DeadzoneStart = 0 };
        Assert.Equal(0, PedalProcessor.Apply(c, 3800), 6);
        Assert.Equal(1, PedalProcessor.Apply(c, 300), 6);
    }

    [Fact]
    public void DeadzoneStartAndEnd()
    {
        var c = Linear();
        c.DeadzoneStart = 0.1;
        c.DeadzoneEnd = 0.1;
        Assert.Equal(0, PedalProcessor.Apply(c, 50), 6);
        Assert.Equal(0, PedalProcessor.Apply(c, 100), 6);
        Assert.Equal(0.5, PedalProcessor.Apply(c, 500), 6);
        Assert.Equal(1, PedalProcessor.Apply(c, 900), 6);
        Assert.Equal(1, PedalProcessor.Apply(c, 950), 6);
    }

    [Fact]
    public void SaturationReachesFullEarly()
    {
        var c = Linear();
        c.Saturation = 0.8;
        Assert.Equal(1, PedalProcessor.Apply(c, 800), 6);
        Assert.Equal(0.5, PedalProcessor.Apply(c, 400), 6);
    }

    [Fact]
    public void SensitivityAboveOneRespondsEarlier()
    {
        var c = Linear();
        c.Sensitivity = 2;
        Assert.True(PedalProcessor.Apply(c, 250) > 0.25);
        Assert.Equal(0, PedalProcessor.Apply(c, 0), 6);
        Assert.Equal(1, PedalProcessor.Apply(c, 1000), 6);
    }

    [Fact]
    public void CustomCurveInterpolates()
    {
        var c = Linear();
        c.Curve = new[] { new CurvePoint(0.5, 0.2) };
        Assert.Equal(0.2, PedalProcessor.Apply(c, 500), 6);
        Assert.Equal(0.1, PedalProcessor.Apply(c, 250), 6);
        Assert.Equal(0.6, PedalProcessor.Apply(c, 750), 6);
    }

    [Fact]
    public void InvalidCalibrationOutputsZeroInsteadOfGarbage()
    {
        var c = new PedalCalibration { RawMin = 100, RawMax = 105 };
        Assert.Equal(0, PedalProcessor.Apply(c, 5000), 6);
        Assert.Equal(0, PedalProcessor.Apply(Linear(), double.NaN), 6);
    }

    [Fact]
    public void ValidationFindsProblems()
    {
        Assert.Empty(Linear().Validate());
        Assert.NotEmpty(new PedalCalibration { RawMin = 5, RawMax = 5 }.Validate());
        Assert.NotEmpty(new PedalCalibration { DeadzoneStart = 0.6, DeadzoneEnd = 0.6 }.Validate());
        Assert.NotEmpty(new PedalCalibration { Sensitivity = 0 }.Validate());
        Assert.NotEmpty(new PedalCalibration { Curve = new[] { new CurvePoint(2, 0) } }.Validate());
        Assert.NotEmpty(new PedalCalibration { RawMin = double.NaN }.Validate());
    }

    [Fact]
    public void SampleCurveCoversFullRange()
    {
        var pts = PedalProcessor.SampleCurve(Linear(), 11);
        Assert.Equal(11, pts.Length);
        Assert.Equal(0, pts[0].Y, 6);
        Assert.Equal(1, pts[^1].Y, 6);
    }
}

public class AxisFilterTests
{
    [Fact]
    public void WithoutSettingsValuesPassThrough()
    {
        var f = new AxisFilter();
        Assert.Equal(0.3, f.Process(0.3), 6);
        Assert.Equal(0.9, f.Process(0.9), 6);
    }

    [Fact]
    public void SmoothingApproachesTargetGradually()
    {
        var f = new AxisFilter { Smoothing = 0.8 };
        f.Process(0);
        var first = f.Process(1);
        Assert.InRange(first, 0.1, 0.3);
        var v = first;
        for (var i = 0; i < 60; i++) v = f.Process(1);
        Assert.True(v > 0.99);
    }

    [Fact]
    public void SingleSpikeIsRejectedButRealStepIsAccepted()
    {
        var f = new AxisFilter { SpikeFilter = true, SpikeThreshold = 0.3 };
        f.Process(0.1);
        Assert.Equal(0.1, f.Process(0.95), 6);  // Spitze
        Assert.Equal(0.1, f.Process(0.1), 6);
        f.Process(0.95);                         // Wieder Sprung ...
        f.Process(0.95);
        Assert.Equal(0.95, f.Process(0.95), 6);  // ... bleibt bestehen -> echte Bewegung
    }

    [Fact]
    public void NaNIsNeverPassedOn()
    {
        var f = new AxisFilter();
        f.Process(0.4);
        Assert.Equal(0.4, f.Process(double.NaN), 6);
    }
}

public class CalibrationSessionTests
{
    private static void Feed(CalibrationSession s, int count, Func<int, double> value)
    {
        for (var i = 0; i < count; i++) s.Feed(value(i));
    }

    [Fact]
    public void FullFlowProducesMinAndMax()
    {
        var s = new CalibrationSession(PedalKind.Gas, 10, 20);
        s.Start();
        Assert.Equal(CalibrationStep.ReleasePedal, s.Step);
        s.Feed(999);                                    // wird in diesem Schritt ignoriert
        s.Advance();
        Feed(s, 10, i => 300 + (i % 3));
        Assert.Equal(CalibrationStep.PressPedal, s.Step);
        s.Advance();
        Feed(s, 20, i => i < 5 ? 1000 + i * 600 : 3800 + (i % 2) * 10);
        Assert.Equal(CalibrationStep.Review, s.Step);

        var cal = new PedalCalibration();
        Assert.True(s.TryApply(cal, out var error), error);
        Assert.InRange(cal.RawMin, 299, 303);
        Assert.InRange(cal.RawMax, 3790, 3815);
        Assert.Equal(CalibrationStep.Idle, s.Step);
    }

    [Fact]
    public void BarelyMovedPedalIsRejectedAndLeavesCalibrationUntouched()
    {
        var s = new CalibrationSession(PedalKind.Gas, 5, 5);
        s.Start();
        s.Advance();
        Feed(s, 5, _ => 500);
        s.Advance();
        Feed(s, 5, _ => 505);

        var cal = new PedalCalibration { RawMin = 111, RawMax = 2222 };
        Assert.False(s.TryApply(cal, out var error));
        Assert.NotNull(error);
        Assert.Equal(111, cal.RawMin, 6);
        Assert.Equal(2222, cal.RawMax, 6);
    }

    [Fact]
    public void DecreasingSensorIsSupported()
    {
        var s = new CalibrationSession(PedalKind.Clutch, 5, 10);
        s.Start();
        s.Advance();
        Feed(s, 5, _ => 3800);
        s.Advance();
        Feed(s, 10, i => 300);
        var cal = new PedalCalibration();
        Assert.True(s.TryApply(cal, out _));
        Assert.Equal(3800, cal.RawMin, 6);
        Assert.Equal(300, cal.RawMax, 6);
    }

    [Fact]
    public void TryApplyBeforeFinishFails()
    {
        var s = new CalibrationSession(PedalKind.Brake);
        s.Start();
        Assert.False(s.TryApply(new PedalCalibration(), out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void AutoRangeTracksExtremes()
    {
        var t = new AutoRangeTracker();
        foreach (var v in new[] { 500.0, 120, 3900, 800, double.NaN }) t.Feed(v);
        Assert.Equal(120, t.Min!.Value, 6);
        Assert.Equal(3900, t.Max!.Value, 6);
        t.Reset();
        Assert.Null(t.Min);
    }
}

public class LoadcellAndConfigTests
{
    [Fact]
    public void CountsPerKgFromKnownWeight()
    {
        Assert.True(LoadcellCalibration.TryComputeCountsPerKg(1000, 21000, 10, out var cpk, out _));
        Assert.Equal(2000, cpk, 6);
    }

    [Theory]
    [InlineData(1000, 1010, 10)]
    [InlineData(1000, 5000, 0)]
    [InlineData(1000, 5000, -3)]
    [InlineData(double.NaN, 5000, 3)]
    public void LoadcellRejectsUnusableInput(double a, double b, double kg) =>
        Assert.False(LoadcellCalibration.TryComputeCountsPerKg(a, b, kg, out _, out var error) || error == null);

    [Fact]
    public void DeviceConfigRoundTripWithCalibrations()
    {
        var gas = new PedalCalibration { RawMin = 310, RawMax = 3790, DeadzoneStart = 0.03, Invert = true };
        var clutch = new PedalCalibration { RawMin = 320, RawMax = 3700 };
        var brake = new PedalCalibration { RawMin = 0, RawMax = 90000, DeadzoneStart = 0.01 };
        var cfg = DeviceConfig.FromCalibrations(gas, clutch, brake, 1500);
        Assert.Equal(310, cfg.GasMin);
        Assert.True(cfg.GasInvert);

        var g2 = new PedalCalibration();
        var c2 = new PedalCalibration();
        var b2 = new PedalCalibration();
        Assert.True(cfg.TryApplyTo(g2, c2, b2, out var cpk, out var errors), string.Join(";", errors));
        Assert.Equal(310, g2.RawMin, 6);
        Assert.Equal(90000, b2.RawMax, 6);
        Assert.Equal(1500, cpk, 6);
    }

    [Fact]
    public void InvalidDeviceConfigIsNotApplied()
    {
        var cfg = new DeviceConfig { GasMin = 1000, GasMax = 1001 };
        var gas = new PedalCalibration { RawMin = 5, RawMax = 4000 };
        Assert.False(cfg.TryApplyTo(gas, new PedalCalibration(), new PedalCalibration(), out _, out var errors));
        Assert.NotEmpty(errors);
        Assert.Equal(5, gas.RawMin, 6);
        Assert.Equal(4000, gas.RawMax, 6);
    }
}
