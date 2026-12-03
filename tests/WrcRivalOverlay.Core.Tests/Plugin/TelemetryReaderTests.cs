using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

public class TelemetryReaderTests
{
    [Fact]
    public void Every_channel_is_read_from_its_SimHub_property()
    {
        var properties = new Dictionary<string, object?>
        {
            ["DataCorePlugin.GameRawData.SessionUpdate.header.packet_uid"] = 426607UL,
            ["DataCorePlugin.GameRawData.SessionStart.header.packet_uid"] = 426603UL,
            ["DataCorePlugin.GameRawData.SessionUpdate.game_mode"] = (byte)7,
            ["DataCorePlugin.GameRawData.SessionUpdate.stage_shakedown"] = true,
            ["DataCorePlugin.GameRawData.SessionUpdate.route_id"] = (ushort)89,
            ["DataCorePlugin.GameRawData.SessionUpdate.vehicle_class_id"] = (ushort)21,
            ["DataCorePlugin.GameRawData.SessionUpdate.stage_current_time"] = 12.5f,
            ["DataCorePlugin.GameRawData.SessionUpdate.stage_progress"] = 0.25,
            ["DataCorePlugin.GameRawData.SessionUpdate.stage_previous_split_time"] = 53.354f,
            ["DataCorePlugin.GameRawData.SessionUpdate.stage_result_status"] = (byte)1,
            ["DataCorePlugin.GameRawData.SessionUpdate.stage_result_time"] = 256.587,
        };

        var sample = TelemetryReader.Read(name => properties.TryGetValue(name, out var v) ? v : null)!;

        Assert.Equal(426607, sample.PacketUid);
        Assert.Equal(426603, sample.SessionStartUid);
        Assert.Equal(7, sample.GameMode);
        Assert.True(sample.Shakedown);
        Assert.Equal(89, sample.RouteId);
        Assert.Equal(21, sample.VehicleClassId);
        Assert.Equal(12.5, sample.StageCurrentTime);
        Assert.Equal(0.25, sample.StageProgress);
        Assert.Equal(53.354, sample.StagePreviousSplitTime, 5);
        Assert.Equal(1, sample.StageResultStatus);
        Assert.Equal(256.587, sample.StageResultTime);
    }

    [Fact]
    public void Without_an_update_packet_there_is_no_sample()
    {
        Assert.Null(TelemetryReader.Read(_ => null));
    }

    [Fact]
    public void Without_a_start_packet_the_session_is_unknown()
    {
        var sample = TelemetryReader.Read(name => name == TelemetryReader.PacketUid ? 5L : null)!;

        Assert.Equal(5, sample.PacketUid);
        Assert.Null(sample.SessionStartUid);
        Assert.Equal(0, sample.GameMode);
        Assert.False(sample.Shakedown);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData(false, 0)]
    [InlineData(3, 3)]
    [InlineData(2.5f, 2.5)]
    [InlineData("1.25", 1.25)]
    [InlineData("n/a", 0)]
    [InlineData(double.NaN, 0)]
    public void Numbers_come_in_any_shape(object? value, double expected)
    {
        Assert.Equal(expected, TelemetryReader.Number(value));
    }

    [Fact]
    public void Odd_values_read_as_zero_or_unknown()
    {
        Assert.Equal(0, TelemetryReader.Number(new object()));
        Assert.Equal(0, TelemetryReader.Number(DateTime.Now));
        Assert.Null(TelemetryReader.Id(new object()));
        Assert.Null(TelemetryReader.Id(true));
        Assert.Null(TelemetryReader.Id("x"));
        Assert.Equal(12, TelemetryReader.Id("12"));
        Assert.Equal(12, TelemetryReader.Id(12.0));
        Assert.Equal(-1, TelemetryReader.Id(ulong.MaxValue));
    }
}
