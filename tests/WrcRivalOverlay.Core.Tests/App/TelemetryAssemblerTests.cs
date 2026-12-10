using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public class TelemetryAssemblerTests
{
    private static DecodedPacket Start(ulong uid) => new() { Kind = PacketKind.SessionStart, PacketUid = uid };

    private static DecodedPacket Update(ulong uid) => new()
    {
        Kind = PacketKind.SessionUpdate,
        PacketUid = uid,
        GameMode = 7,
        StageShakedown = true,
        RouteId = 89,
        VehicleClassId = 21,
        StageCurrentTime = 12.5f,
        StageProgress = -0.0006f,
        StagePreviousSplitTime = 53.354f,
        StageResultStatus = 1,
        StageResultTime = 140.307f,
    };

    [Fact]
    public void An_update_becomes_a_sample_with_every_channel()
    {
        var sample = new TelemetryAssembler().Add(Update(426607))!;

        Assert.Equal(426607, sample.PacketUid);
        Assert.Equal(7, sample.GameMode);
        Assert.True(sample.Shakedown);
        Assert.Equal(89, sample.RouteId);
        Assert.Equal(21, sample.VehicleClassId);
        Assert.Equal(12.5, sample.StageCurrentTime);
        Assert.Equal(1, sample.StageResultStatus);
    }

    [Fact]
    public void Floats_widen_to_the_same_doubles_the_plugin_gets_from_SimHub()
    {
        // SimHub hands the plugin the game's float32 values, which TelemetryReader widens with Convert.ToDouble.
        var sample = new TelemetryAssembler().Add(Update(1))!;

        Assert.Equal(Convert.ToDouble(-0.0006f), sample.StageProgress);
        Assert.Equal(Convert.ToDouble(53.354f), sample.StagePreviousSplitTime);
        Assert.Equal(Convert.ToDouble(140.307f), sample.StageResultTime);
    }

    [Fact]
    public void A_float_that_is_not_a_finite_number_reads_as_zero_as_in_the_plugin()
    {
        var packet = Update(1);
        packet.StageCurrentTime = float.NaN;
        packet.StageProgress = float.PositiveInfinity;
        packet.StageResultTime = float.NegativeInfinity;

        var sample = new TelemetryAssembler().Add(packet)!;

        Assert.Equal(0, sample.StageCurrentTime);
        Assert.Equal(0, sample.StageProgress);
        Assert.Equal(0, sample.StageResultTime);
    }

    [Fact]
    public void Before_any_start_packet_the_session_start_is_unknown()
    {
        Assert.Null(new TelemetryAssembler().Add(Update(10))!.SessionStartUid);
    }

    [Fact]
    public void A_start_packet_gives_no_sample_and_its_uid_goes_on_the_updates_after_it()
    {
        var assembler = new TelemetryAssembler();

        Assert.Null(assembler.Add(Start(426603)));
        Assert.Equal(426603, assembler.Add(Update(426607))!.SessionStartUid);
        Assert.Equal(426603, assembler.Add(Update(426611))!.SessionStartUid);
        Assert.Null(assembler.Add(Start(439237)));
        Assert.Equal(439237, assembler.Add(Update(439243))!.SessionStartUid);
    }

    [Fact]
    public void An_update_that_repeats_the_uid_before_it_is_skipped()
    {
        var assembler = new TelemetryAssembler();

        Assert.NotNull(assembler.Add(Update(20)));
        Assert.Null(assembler.Add(Update(20)));
        Assert.NotNull(assembler.Add(Update(24)));
        Assert.NotNull(assembler.Add(Update(20)));
    }

    [Fact]
    public void A_start_packet_between_two_updates_does_not_hide_a_repeat()
    {
        var assembler = new TelemetryAssembler();

        assembler.Add(Update(20));
        assembler.Add(Start(21));

        Assert.Null(assembler.Add(Update(20)));
    }

    [Fact]
    public void A_uid_above_what_a_long_holds_wraps_as_the_plugin_reads_it()
    {
        var assembler = new TelemetryAssembler();
        assembler.Add(Start(ulong.MaxValue));

        var sample = assembler.Add(Update(0x8000000000000005UL))!;

        Assert.Equal(unchecked((long)0x8000000000000005UL), sample.PacketUid);
        Assert.Equal(-1, sample.SessionStartUid);
    }
}
