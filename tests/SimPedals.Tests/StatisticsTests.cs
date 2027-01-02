using SimPedals.Core.Statistics;
using Xunit;

namespace SimPedals.Tests;

public class StatisticsTests
{
    private static UsageSample Sample(double? gas = 0, byte motor = 0, bool connected = true, bool abs = false,
        bool game = false, double dt = 0.01) =>
        new(dt, connected, connected, gas, 0, null, null, motor, 0, 0, game, abs, false, null);

    private static void Run(UsageTracker t, UsageSample s, int steps)
    {
        for (var i = 0; i < steps; i++) t.Add(s);
    }

    [Fact]
    public void OperatingHoursCountOnlyWithConnectedDevice()
    {
        var t = new UsageTracker();
        Run(t, Sample(), 100);
        Run(t, Sample(connected: false), 100);
        var c = t.Total();
        Assert.Equal(2.0, c.AppSeconds, 6);
        Assert.Equal(1.0, c.OperatingSeconds, 6);
        Assert.Equal(1, c.Connections);
        Assert.Equal(1, c.ConnectionLosses);
    }

    [Fact]
    public void NoiseAroundThresholdCountsOnePress()
    {
        var t = new UsageTracker();
        foreach (var v in new[] { 0.0, 0.11, 0.09, 0.11, 0.97, 0.94, 0.96, 0.5, 0.0 }) t.Add(Sample(gas: v));
        var gas = t.Total().Gas;
        Assert.Equal(1, gas.Actuations);
        Assert.Equal(1, gas.FullPresses);
        Assert.Equal(1, gas.PeakHistogram[9]);
        Assert.Equal(0.97, gas.AveragePeak, 6);
    }

    [Fact]
    public void DataGapDoesNotCreatePeak()
    {
        var t = new UsageTracker();
        t.Add(Sample(gas: 0.8));
        t.Add(Sample(gas: null));
        t.Add(Sample(gas: 0));
        Assert.Equal(0, t.Total().Gas.PeakCount);
    }

    [Fact]
    public void PulsedMotorIsOneEffect()
    {
        var t = new UsageTracker();
        for (var i = 0; i < 3; i++)
        {
            Run(t, Sample(motor: 255), 10);
            Run(t, Sample(), 10);
        }
        var m = t.Total().MotorBrake;
        Assert.Equal(1, m.Effects);
        Assert.Equal(0.3, m.RunSeconds, 6);
        Assert.Equal(0.5, m.LongestEffectSeconds, 6);
        Assert.Equal(100, m.AveragePercent, 6);

        Run(t, Sample(), 100);
        t.Add(Sample(motor: 128));
        Assert.Equal(2, t.Total().MotorBrake.Effects);
    }

    [Fact]
    public void AbsCountsStartsOnlyWithTelemetry()
    {
        var t = new UsageTracker();
        t.Add(Sample(abs: true));
        Run(t, Sample(abs: true, game: true), 5);
        t.Add(Sample(game: true));
        t.Add(Sample(abs: true, game: true));
        Assert.Equal(2, t.Total().AbsEvents);
    }

    [Fact]
    public void LongPauseIsNotCounted()
    {
        var t = new UsageTracker();
        t.Add(Sample(dt: 3600));
        Assert.True(t.Total().OperatingSeconds < 1);
    }

    [Fact]
    public void SaveLoadDaysAndReset()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(dir, "statistics.json");
        var date = new DateTime(2027, 1, 1);
        var t = new UsageTracker(() => date);
        Run(t, Sample(motor: 255), 10);
        date = date.AddDays(1);
        Run(t, Sample(), 10);
        t.Save(path);

        var loaded = new UsageTracker(() => date);
        loaded.Load(path);
        Assert.Equal("2027-01-01", loaded.Since);
        Assert.Equal(2, loaded.Days().Count);
        Assert.Equal(0.2, loaded.Total().OperatingSeconds, 6);
        Assert.Equal(3, loaded.ToCsv().Trim().Split('\n').Length);

        loaded.ResetMotor(MotorSlot.Brake);
        Assert.Equal(0, loaded.Total().MotorBrake.RunSeconds);
        Assert.Equal(0.2, loaded.Total().OperatingSeconds, 6);
        loaded.ResetAll();
        Assert.Empty(loaded.Days());
        Directory.Delete(dir, true);
    }

    [Fact]
    public void DamagedFileStartsEmpty()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(dir, "statistics.json");
        File.WriteAllText(path, "{ \"Total\": { \"Gas\": null }, \"Days\": [null] }");
        var t = new UsageTracker();
        t.Load(path);
        t.Add(Sample(gas: 0.5));
        Assert.Equal(1, t.Total().Gas.Actuations);
        File.WriteAllText(path, "kaputt");
        t.Load(path);
        Assert.Equal(0, t.Total().Gas.Actuations);
        Directory.Delete(dir, true);
    }
}
