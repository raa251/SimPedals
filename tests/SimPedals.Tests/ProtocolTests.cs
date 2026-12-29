using SimPedals.Core.SerialCommunication;
using Xunit;

namespace SimPedals.Tests;

public class JsonLineParserTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ParsesTelemetryFromSpecExample()
    {
        const string line = "{\"type\":\"telemetry\",\"gasRaw\":2100,\"gasAxis\":500,\"clutchRaw\":1800,\"clutchPresent\":true,\"clutchAxis\":700,\"brakeRaw\":50000,\"brakeKg\":12.5,\"brakeAxis\":650,\"hx711Ready\":true}";
        Assert.True(JsonLineParser.TryParse(line, Now, out var msg, out var error), error);
        var t = Assert.IsType<TelemetryMessage>(msg).Telemetry;
        Assert.Equal(2100, t.GasRaw);
        Assert.Equal(500, t.GasAxis);
        Assert.Equal(1800, t.ClutchRaw);
        Assert.True(t.ClutchPresent);
        Assert.Equal(700, t.ClutchAxis);
        Assert.Equal(50000, t.BrakeRaw);
        Assert.Equal(12.5, t.BrakeKg, 3);
        Assert.Equal(650, t.BrakeAxis);
        Assert.True(t.Hx711Ready);
    }

    [Fact]
    public void ReadsOptionalHx711Rate()
    {
        Assert.True(JsonLineParser.TryParse("{\"type\":\"telemetry\",\"gasRaw\":1,\"brakeRaw\":279000,\"hx711Ready\":true,\"hx711Rate\":10}", Now, out var msg, out _));
        Assert.Equal(10, Assert.IsType<TelemetryMessage>(msg).Telemetry.Hx711Rate, 3);
    }

    [Fact]
    public void MissingOptionalFieldsFallBackToSafeValues()
    {
        Assert.True(JsonLineParser.TryParse("{\"type\":\"telemetry\",\"gasRaw\":10,\"brakeRaw\":20}", Now, out var msg, out _));
        var t = Assert.IsType<TelemetryMessage>(msg).Telemetry;
        Assert.False(t.ClutchPresent);
        Assert.False(t.Hx711Ready);
        Assert.Equal(0, t.BrakeKg, 3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("{\"type\":\"telemetry\",\"gasRaw\":21")]            // abgeschnitten
    [InlineData("{\"type\":\"telemetry\",\"gasRaw\":}")]             // kaputt
    [InlineData("{\"gasRaw\":1,\"brakeRaw\":2}")]                    // kein type
    [InlineData("{\"type\":\"telemetry\",\"gasRaw\":\"abc\",\"brakeRaw\":2}")]
    [InlineData("{\"type\":\"telemetry\",\"brakeRaw\":2}")]          // gasRaw fehlt
    [InlineData("[1,2,3]")]
    [InlineData("{\"type\":\"telemetry\",\"gasRaw\":1e99,\"brakeRaw\":2}")]
    public void BadLinesAreRejectedWithoutThrowing(string line)
    {
        Assert.False(JsonLineParser.TryParse(line, Now, out var msg, out var error));
        Assert.Null(msg);
        Assert.NotNull(error);
    }

    [Fact]
    public void NullAndHugeLinesAreRejected()
    {
        Assert.False(JsonLineParser.TryParse(null, Now, out _, out _));
        var huge = "{\"type\":\"x\",\"pad\":\"" + new string('a', JsonLineParser.MaxLineLength) + "\"}";
        Assert.False(JsonLineParser.TryParse(huge, Now, out _, out _));
    }

    [Fact]
    public void NumbersAsStringsAreAccepted()
    {
        Assert.True(JsonLineParser.TryParse("{\"type\":\"telemetry\",\"gasRaw\":\"123\",\"brakeRaw\":4.6}", Now, out var msg, out _));
        var t = Assert.IsType<TelemetryMessage>(msg).Telemetry;
        Assert.Equal(123, t.GasRaw);
        Assert.Equal(5, t.BrakeRaw);
    }

    [Fact]
    public void ParsesConfig()
    {
        const string line = "{\"type\":\"config\",\"gasMin\":300,\"gasMax\":3800,\"gasDeadzone\":0.02,\"gasInvert\":false,\"clutchMin\":310,\"clutchMax\":3700,\"brakeMin\":0,\"brakeMax\":100000,\"brakeInvert\":true,\"loadcellCountsPerKg\":1234.5}";
        Assert.True(JsonLineParser.TryParse(line, Now, out var msg, out var error), error);
        var c = Assert.IsType<ConfigMessage>(msg).Config;
        Assert.Equal(300, c.GasMin);
        Assert.Equal(3800, c.GasMax);
        Assert.Equal(310, c.ClutchMin);
        Assert.True(c.BrakeInvert);
        Assert.Equal(1234.5, c.LoadcellCountsPerKg, 3);
    }

    [Fact]
    public void IncompleteConfigIsRejected()
    {
        Assert.False(JsonLineParser.TryParse("{\"type\":\"config\",\"gasMin\":300}", Now, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void OtherMessagesCarryFirmwareVersion()
    {
        Assert.True(JsonLineParser.TryParse("{\"type\":\"pong\",\"fw\":\"1.2.3\"}", Now, out var msg, out _));
        var g = Assert.IsType<GenericMessage>(msg);
        Assert.Equal("pong", g.Type);
        Assert.Equal("1.2.3", g.FirmwareVersion);
    }
}

public class LineAssemblerTests
{
    [Fact]
    public void SplitsLinesAcrossChunksAndHandlesCrLf()
    {
        var a = new LineAssembler();
        var lines = new List<string>();
        a.Append("{\"a\":1}\r\n{\"b\"", lines);
        a.Append(":2}\n\n{\"c\":3}", lines);
        Assert.Equal(2, lines.Count);
        Assert.Equal("{\"a\":1}", lines[0]);
        Assert.Equal("{\"b\":2}", lines[1]);
        a.Append("\n", lines);
        Assert.Equal(3, lines.Count);
        Assert.Equal("{\"c\":3}", lines[2]);
    }

    [Fact]
    public void OverlongLineIsDiscardedAndNextLineSurvives()
    {
        var a = new LineAssembler(16);
        var lines = new List<string>();
        a.Append(new string('x', 100) + "\nok\n", lines);
        Assert.Equal(1, lines.Count);
        Assert.Equal("ok", lines[0]);
        Assert.Equal(1, a.OverflowCount);
    }
}

public class CommandTests
{
    [Fact]
    public void MotorCommandMatchesSpec() =>
        Assert.Equal("{\"cmd\":\"motors\",\"brake\":150,\"gas\":50,\"clutch\":100}", Commands.Motors(150, 50, 100));

    [Fact]
    public void SimpleCommandsMatchSpec()
    {
        Assert.Equal("{\"cmd\":\"ping\"}", Commands.Ping);
        Assert.Equal("{\"cmd\":\"getConfig\"}", Commands.GetConfig);
        Assert.Equal("{\"cmd\":\"tare\"}", Commands.Tare);
        Assert.Equal("{\"cmd\":\"stop\"}", Commands.Stop);
    }

    [Fact]
    public void ConfigCommandRoundTripsThroughParser()
    {
        var cfg = new DeviceConfig { GasMin = 311, GasMax = 3777, GasDeadzone = 0.03, GasInvert = true, BrakeMax = 90000, LoadcellCountsPerKg = 987.5 };
        var json = Commands.Config(cfg).Replace("\"cmd\":\"config\"", "\"type\":\"config\"");
        Assert.True(JsonLineParser.TryParse(json, DateTime.UtcNow, out var msg, out var error), error);
        var back = Assert.IsType<ConfigMessage>(msg).Config;
        Assert.Equal(311, back.GasMin);
        Assert.Equal(3777, back.GasMax);
        Assert.Equal(0.03, back.GasDeadzone, 6);
        Assert.True(back.GasInvert);
        Assert.Equal(90000, back.BrakeMax);
        Assert.Equal(987.5, back.LoadcellCountsPerKg, 3);
    }
}

public class TelemetryCounterTests
{
    [Theory]
    [InlineData("{\"type\":\"telemetry\",\"gasRaw\":1,\"brakeRaw\":2,\"seq\":7,\"ms\":1234}", 7, 1234)]
    [InlineData("{\"type\":\"telemetry\",\"gasRaw\":1,\"brakeRaw\":2}", -1, -1)]
    public void SequenceAndDeviceTimeAreOptional(string line, long sequence, long ms)
    {
        Assert.True(JsonLineParser.TryParse(line, DateTime.UtcNow, out var message, out _));
        var t = Assert.IsType<TelemetryMessage>(message).Telemetry;
        Assert.Equal(sequence, t.Sequence);
        Assert.Equal(ms, t.DeviceMs);
    }
}
