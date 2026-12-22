using System.Buffers.Binary;
using SimPedals.Core.GameController;
using SimPedals.Core.Haptics;
using SimPedals.Core.Telemetry;
using Xunit;

namespace SimPedals.Tests;

public class HapticEngineTests
{
    private static HapticSettings Settings()
    {
        var s = new HapticSettings();
        s.Brake.FrequencyHz = 0;   // Dauerton, damit die Tests nicht vom Zeitpunkt abhaengen
        s.Gas.FrequencyHz = 0;
        s.Clutch.FrequencyHz = 0;
        return s;
    }

    private static TelemetrySnapshot Receiving(Action<TelemetryData>? _ = null, bool? abs = null, double? absStrength = null, bool? tc = null, int? gear = null) =>
        new(TelemetryState.Receiving, GameKind.AssettoCorsaCompetizione, "",
            new TelemetryData { Game = GameKind.AssettoCorsaCompetizione, AbsActive = abs, AbsStrength = absStrength, TcActive = tc, Gear = gear },
            DateTime.UtcNow);

    private static HapticInput Input(TelemetrySnapshot? t = null, bool connected = true, double? brake = 0, double? clutch = null, double now = 10) =>
        new(connected, brake, 0, clutch, t, now);

    [Fact]
    public void NothingHappensWithoutTelemetryOrPedalInput() =>
        Assert.Equal(HapticOutput.Off, new HapticEngine().Compute(Settings(), Input()));

    [Fact]
    public void AbsStrengthScalesMotorAndGlobalMaxCaps()
    {
        var e = new HapticEngine();
        var half = e.Compute(Settings(), Input(Receiving(abs: true, absStrength: 0.5)));
        Assert.Equal(159, half.Brake.Value);   // 25 + 75*0.5 = 62.5 %

        var full = e.Compute(Settings(), Input(Receiving(abs: true, absStrength: 1.0)));
        Assert.Equal(204, full.Brake.Value);   // 100 % wird auf GlobalMax 80 % begrenzt
        Assert.Equal(0, full.Gas.Value);
        Assert.Equal(0, full.Clutch.Value);
    }

    [Fact]
    public void AbsWithoutStrengthInformationRunsAtFullConfiguredLevel() =>
        Assert.Equal(204, new HapticEngine().Compute(Settings(), Input(Receiving(abs: true))).Brake.Value);

    [Fact]
    public void NoEffectsFromStaleOrMissingTelemetry()
    {
        var e = new HapticEngine();
        var data = new TelemetryData { AbsActive = true, TcActive = true };
        foreach (var state in new[] { TelemetryState.Stale, TelemetryState.NoGame, TelemetryState.Error, TelemetryState.GameDetected })
        {
            var snap = new TelemetrySnapshot(state, GameKind.AssettoCorsa, "", data, DateTime.UtcNow);
            Assert.Equal(HapticOutput.Off, e.Compute(Settings(), Input(snap)));
        }
        Assert.Equal(HapticOutput.Off, e.Compute(Settings(), Input(null)));
    }

    [Fact]
    public void UnknownFieldsAreNeverInvented()
    {
        // AbsActive == null: Spiel liefert kein ABS -> kein Effekt
        Assert.Equal(HapticOutput.Off, new HapticEngine().Compute(Settings(), Input(Receiving())));
    }

    [Fact]
    public void ConnectionLossOrMasterOffSilencesEverythingEvenDuringTest()
    {
        var e = new HapticEngine();
        e.StartTest(MotorId.Brake, 10);
        Assert.Equal(HapticOutput.Off, e.Compute(Settings(), Input(Receiving(abs: true), connected: false)));

        var s = Settings();
        s.MasterEnabled = false;
        Assert.Equal(HapticOutput.Off, e.Compute(s, Input(Receiving(abs: true))));
    }

    [Fact]
    public void DisabledMotorStaysOff()
    {
        var s = Settings();
        s.Brake.Enabled = false;
        Assert.Equal(0, new HapticEngine().Compute(s, Input(Receiving(abs: true, absStrength: 1))).Brake.Value);
    }

    [Fact]
    public void ThresholdSuppressesWeakAbs()
    {
        var s = Settings();
        s.Brake.AbsThreshold = 0.5;
        Assert.Equal(0, new HapticEngine().Compute(s, Input(Receiving(abs: true, absStrength: 0.3))).Brake.Value);
    }

    [Fact]
    public void TcDrivesGasMotor()
    {
        var o = new HapticEngine().Compute(Settings(), Input(Receiving(tc: true)));
        Assert.True(o.Gas.Value > 0);
        Assert.Equal(0, o.Brake.Value);
    }

    [Fact]
    public void HardBrakingWorksFromPedalPositionAlone()
    {
        var s = Settings();
        s.Brake.HardBrakingEnabled = true;
        var e = new HapticEngine();
        Assert.True(e.Compute(s, Input(null, brake: 0.9)).Brake.Value > 0);
        Assert.Equal(0, e.Compute(s, Input(null, brake: 0.5)).Brake.Value);
        Assert.Equal(0, e.Compute(s, Input(null, brake: null)).Brake.Value);
    }

    [Fact]
    public void ClutchBitePointWorksWithoutTelemetry()
    {
        var s = Settings();
        s.Clutch.BitePoint = 0.5;
        s.Clutch.BiteWidth = 0.1;
        var e = new HapticEngine();
        Assert.Equal(204, e.Compute(s, Input(null, clutch: 0.5)).Clutch.Value);
        Assert.True(e.Compute(s, Input(null, clutch: 0.55)).Clutch.Value > 0);
        Assert.Equal(0, e.Compute(s, Input(null, clutch: 0.9)).Clutch.Value);
        Assert.Equal(0, e.Compute(s, Input(null, clutch: 0.0)).Clutch.Value);
    }

    [Fact]
    public void ClutchMotorIsDisabledWithoutClutchEvenForTests()
    {
        var e = new HapticEngine();
        e.StartTest(MotorId.Clutch, 10);
        Assert.Equal(0, e.Compute(Settings(), Input(null, clutch: null)).Clutch.Value);
    }

    [Fact]
    public void FullPressVibrationIsOptional()
    {
        var s = Settings();
        s.Clutch.BitePoint = 0.3;
        s.Clutch.BiteWidth = 0.05;
        var e = new HapticEngine();
        Assert.Equal(0, e.Compute(s, Input(null, clutch: 1.0)).Clutch.Value);
        s.Clutch.FullPressEnabled = true;
        Assert.True(e.Compute(s, Input(null, clutch: 1.0)).Clutch.Value > 0);
    }

    [Fact]
    public void ShiftPulseOnGearChangeOnly()
    {
        var s = Settings();
        s.Clutch.ShiftPulseEnabled = true;
        s.Clutch.BiteWidth = 0;
        s.Clutch.ShiftPulseMs = 100;
        var e = new HapticEngine();

        Assert.Equal(0, e.Compute(s, Input(Receiving(gear: 3), clutch: 1.0, now: 1.00)).Clutch.Value); // erster Wert: kein Impuls
        Assert.Equal(0, e.Compute(s, Input(Receiving(gear: 3), clutch: 1.0, now: 1.05)).Clutch.Value);
        Assert.True(e.Compute(s, Input(Receiving(gear: 4), clutch: 1.0, now: 1.10)).Clutch.Value > 0);   // Wechsel
        Assert.True(e.Compute(s, Input(Receiving(gear: 4), clutch: 1.0, now: 1.15)).Clutch.Value > 0);
        Assert.Equal(0, e.Compute(s, Input(Receiving(gear: 4), clutch: 1.0, now: 1.30)).Clutch.Value);  // vorbei
    }

    [Fact]
    public void TelemetryGapDoesNotCreateFalseShiftPulse()
    {
        var s = Settings();
        s.Clutch.ShiftPulseEnabled = true;
        s.Clutch.BiteWidth = 0;
        var e = new HapticEngine();
        e.Compute(s, Input(Receiving(gear: 3), clutch: 1.0, now: 1));
        e.Compute(s, Input(null, clutch: 1.0, now: 2));            // Telemetrie weg
        Assert.Equal(0, e.Compute(s, Input(Receiving(gear: 5), clutch: 1.0, now: 3)).Clutch.Value);
    }

    [Fact]
    public void TestRunsIndependentlyOfGameAndExpires()
    {
        var e = new HapticEngine();
        e.StartTest(MotorId.Gas, 10, 1.5);
        Assert.True(e.Compute(Settings(), Input(null, now: 10.5)).Gas.Value > 0);
        Assert.Equal(0, e.Compute(Settings(), Input(null, now: 12)).Gas.Value);
    }

    [Fact]
    public void FrequencyPulsesTheMotor()
    {
        var s = Settings();
        s.Brake.FrequencyHz = 10;
        var snap = Receiving(abs: true, absStrength: 1);
        var e = new HapticEngine();
        Assert.True(e.Compute(s, Input(snap, now: 0.01)).Brake.Value > 0);   // erste Halbperiode
        Assert.Equal(0, e.Compute(s, Input(snap, now: 0.07)).Brake.Value);   // zweite Halbperiode
    }
}

public class TelemetryParserTests
{
    [Fact]
    public void AccPhysicsFieldsAreReadFromDocumentedOffsets()
    {
        var page = new byte[800];
        void I(int o, int v) => BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(o, 4), v);
        void F(int o, float v) => BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(o, 4), BitConverter.SingleToInt32Bits(v));

        I(AccPhysicsParser.OffPacketId, 4711);
        F(AccPhysicsParser.OffGas, 0.75f);
        F(AccPhysicsParser.OffBrake, 0.5f);
        F(AccPhysicsParser.OffClutch, 0.25f);
        F(AccPhysicsParser.OffSpeedKmh, 123.5f);
        I(AccPhysicsParser.OffGear, 4);
        I(AccPhysicsParser.OffAbsInAction, 1);
        F(AccPhysicsParser.OffAbs, 0.6f);
        I(AccPhysicsParser.OffTcInAction, 0);
        F(AccPhysicsParser.OffBrakePressure + 8, 9.5f);

        Assert.True(AccPhysicsParser.TryParse(page, DateTime.UtcNow, GameKind.AssettoCorsaCompetizione, out var id, out var d));
        Assert.Equal(4711, id);
        Assert.Equal(0.75, d!.Gas!.Value, 4);
        Assert.Equal(0.5, d.Brake!.Value, 4);
        Assert.Equal(0.25, d.Clutch!.Value, 4);
        Assert.Equal(123.5, d.SpeedKmh!.Value, 3);
        Assert.Equal(4, d.Gear);
        Assert.True(d.AbsActive);
        Assert.Equal(0.6, d.AbsStrength!.Value, 4);
        Assert.False(d.TcActive);
        Assert.Equal(0, d.TcStrength!.Value, 6);
        Assert.Equal(9.5, d.BrakePressure!.Value, 3);
    }

    [Fact]
    public void AccLevelSettingAboveOneMeansFullStrength()
    {
        var page = new byte[800];
        BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(AccPhysicsParser.OffTcInAction, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(AccPhysicsParser.OffTc, 4), BitConverter.SingleToInt32Bits(4f));
        Assert.True(AccPhysicsParser.TryParse(page, DateTime.UtcNow, GameKind.AssettoCorsaCompetizione, out _, out var d));
        Assert.Equal(1.0, d!.TcStrength!.Value, 6);
    }

    [Fact]
    public void AccGarbageOrShortPagesAreRejected()
    {
        Assert.False(AccPhysicsParser.TryParse(new byte[100], DateTime.UtcNow, GameKind.AssettoCorsaCompetizione, out _, out _));
        var bad = new byte[800];
        BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(AccPhysicsParser.OffGas, 4), BitConverter.SingleToInt32Bits(float.NaN));
        Assert.False(AccPhysicsParser.TryParse(bad, DateTime.UtcNow, GameKind.AssettoCorsaCompetizione, out _, out _));
        BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(AccPhysicsParser.OffGas, 4), BitConverter.SingleToInt32Bits(7f));
        Assert.False(AccPhysicsParser.TryParse(bad, DateTime.UtcNow, GameKind.AssettoCorsaCompetizione, out _, out _));
    }

    private static byte[] AcPacket(bool packed, int length = 328)
    {
        var p = new byte[length];
        p[0] = (byte)'a';
        void I(int o, int v) => BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(o, 4), v);
        void F(int o, float v) => I(o, BitConverter.SingleToInt32Bits(v));
        if (!packed)
        {
            I(4, length);
            F(8, 88f);
            p[21] = 1; p[22] = 0;
            F(56, 0.9f); F(60, 0.1f); F(64, 0.4f);
            I(76, 3);
        }
        else
        {
            I(1, length);
            F(5, 88f);
            p[18] = 1; p[19] = 0;
            F(51, 0.9f); F(55, 0.1f); F(59, 0.4f);
            I(71, 3);
        }
        return p;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AcUdpLayoutIsDetectedFromSizeField(bool packed)
    {
        Assert.True(AcRtCarInfoParser.TryParse(AcPacket(packed), DateTime.UtcNow, out var d, out var error), error);
        Assert.Equal(88, d!.SpeedKmh!.Value, 3);
        Assert.True(d.AbsActive);
        Assert.False(d.TcActive);
        Assert.Equal(0.9, d.Gas!.Value, 4);
        Assert.Equal(0.1, d.Brake!.Value, 4);
        Assert.Equal(0.4, d.Clutch!.Value, 4);
        Assert.Equal(3, d.Gear);
        Assert.Null(d.AbsStrength);   // AC liefert nur Flags
    }

    [Fact]
    public void AcUdpUnknownLayoutIsRefusedInsteadOfGuessed()
    {
        var p = AcPacket(false);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(4, 4), 999);
        Assert.False(AcRtCarInfoParser.TryParse(p, DateTime.UtcNow, out _, out var error));
        Assert.NotNull(error);
        Assert.False(AcRtCarInfoParser.TryParse(new byte[10], DateTime.UtcNow, out _, out _));
        var wrongId = AcPacket(false);
        wrongId[0] = (byte)'x';
        Assert.False(AcRtCarInfoParser.TryParse(wrongId, DateTime.UtcNow, out _, out _));
    }
}

public class TelemetryManagerTests
{
    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan t) => _now += t;
    }

    private sealed class FakeAdapter : ITelemetryAdapter
    {
        public bool Running;
        public PollResult Next = PollResult.Waiting();
        public int Starts, Stops;
        public GameKind Game => GameKind.AssettoCorsaCompetizione;
        public string Name => "Fake";
        public bool IsGameRunning() => Running;
        public void Start() => Starts++;
        public void Stop() => Stops++;
        public PollResult Poll() => Next;
        public void Dispose() { }
    }

    private static TelemetryData Data(bool live = true) => new() { Game = GameKind.AssettoCorsaCompetizione, AbsActive = true, IsLive = live };

    [Fact]
    public void WalksThroughAllFiveStates()
    {
        var time = new ManualTime();
        var a = new FakeAdapter();
        var m = new TelemetryManager(new[] { a }, null, time) { StaleAfter = TimeSpan.FromSeconds(1) };

        m.Tick();
        Assert.Equal(TelemetryState.NoGame, m.Current.State);

        a.Running = true;
        time.Advance(TimeSpan.FromSeconds(2));
        m.Tick();
        Assert.Equal(TelemetryState.GameDetected, m.Current.State);
        Assert.Equal(1, a.Starts);
        Assert.Null(m.Current.Data);

        a.Next = new PollResult(Data(), true);
        time.Advance(TimeSpan.FromMilliseconds(20));
        m.Tick();
        Assert.Equal(TelemetryState.Receiving, m.Current.State);
        Assert.NotNull(m.Current.Data);

        a.Next = new PollResult(Data(), false);
        time.Advance(TimeSpan.FromSeconds(2));
        m.Tick();
        Assert.Equal(TelemetryState.Stale, m.Current.State);
        Assert.Null(m.Current.Data);          // veraltete Werte werden nie weitergegeben

        a.Next = PollResult.Failed("kaputt");
        m.Tick();
        Assert.Equal(TelemetryState.Error, m.Current.State);

        a.Running = false;
        time.Advance(TimeSpan.FromSeconds(2));
        m.Tick();
        Assert.Equal(TelemetryState.NoGame, m.Current.State);
        Assert.Equal(1, a.Stops);
    }

    [Fact]
    public void NotLiveSessionIsNotReceiving()
    {
        var time = new ManualTime();
        var a = new FakeAdapter { Running = true, Next = new PollResult(Data(live: false), true, null, "Menue") };
        var m = new TelemetryManager(new[] { a }, null, time);
        m.Tick();
        Assert.Equal(TelemetryState.GameDetected, m.Current.State);
        Assert.Null(m.Current.Data);
    }

    [Fact]
    public void ThrowingAdapterBecomesErrorStateNotCrash()
    {
        var time = new ManualTime();
        var m = new TelemetryManager(new ITelemetryAdapter[] { new ThrowingAdapter() }, null, time);
        m.Tick();
        Assert.Equal(TelemetryState.Error, m.Current.State);
    }

    private sealed class ThrowingAdapter : ITelemetryAdapter
    {
        public GameKind Game => GameKind.AssettoCorsa;
        public string Name => "Throwing";
        public bool IsGameRunning() => true;
        public void Start() { }
        public void Stop() { }
        public PollResult Poll() => throw new InvalidOperationException("boom");
        public void Dispose() { }
    }

    [Fact]
    public void DisabledManagerReportsNoGame()
    {
        var a = new FakeAdapter { Running = true, Next = new PollResult(Data(), true) };
        var m = new TelemetryManager(new[] { a }, null, new ManualTime()) { Enabled = false };
        m.Tick();
        Assert.Equal(TelemetryState.NoGame, m.Current.State);
    }
}

public class ControllerTests
{
    [Fact]
    public void MappingRejectsDuplicateAxesAndBadDevice()
    {
        Assert.True(new ControllerMapping().IsValid);
        Assert.False(new ControllerMapping { Brake = ControllerAxis.X }.IsValid);
        Assert.False(new ControllerMapping { DeviceId = 0 }.IsValid);
        Assert.False(new ControllerMapping { DeviceId = 17 }.IsValid);
    }

    [Fact]
    public void NullBackendRecordsFrames()
    {
        var c = GameControllerFactory.Create(GameControllerFactory.None);
        Assert.True(c.Connect(new ControllerMapping()));
        c.Update(new AxisFrame(0.1, 0.2, null));
        Assert.Equal(0.2, c.LastFrame.Brake, 6);
        Assert.Null(c.LastFrame.Clutch);
    }

    [Fact]
    public void VJoyWithoutDriverFailsGracefully()
    {
        var c = GameControllerFactory.Create(GameControllerFactory.VJoy);
        Assert.False(c.Connect(new ControllerMapping()));
        Assert.NotEqual(ControllerStatus.Ready, c.Status);
        c.Update(new AxisFrame(1, 1, 1));  // darf nicht werfen
        c.Dispose();
    }
}
