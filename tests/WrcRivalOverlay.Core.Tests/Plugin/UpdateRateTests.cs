using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

public class UpdateRateTests
{
    [Fact]
    public void Says_the_rate_once_a_minute()
    {
        var rate = new UpdateRate();
        var start = new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
        string? line = null;
        // 60 updates a second, every second one repeating the previous packet.
        for (var i = 0; i <= 3600 && line == null; i++)
            line = rate.Count(start + TimeSpan.FromSeconds(i / 60.0), i / 2);

        Assert.Equal("Data updates: 60.0 a second, new EA WRC packets: 30.0 a second, over 60 s.", line);
        Assert.Null(rate.Count(start + TimeSpan.FromSeconds(61), 99999));
    }

    [Fact]
    public void Updates_without_EA_WRC_data_count_no_packets()
    {
        var rate = new UpdateRate();
        var start = DateTimeOffset.UnixEpoch;
        rate.Count(start, null);

        Assert.Equal("Data updates: 0.0 a second, new EA WRC packets: 0.0 a second, over 120 s.", rate.Count(start + TimeSpan.FromSeconds(120), null));
    }
}
