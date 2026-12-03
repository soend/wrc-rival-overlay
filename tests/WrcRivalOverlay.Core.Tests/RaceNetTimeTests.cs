using WrcRivalOverlay.Core.RaceNet;

namespace WrcRivalOverlay.Core.Tests;

public class RaceNetTimeTests
{
    [Theory]
    [InlineData("00:07:44.5240000", 464_524)]
    [InlineData("01:05:13.4230000", 3_913_423)]
    [InlineData("00:37:23", 2_243_000)] // SS5 board, the Driver's timeAccumulated has no fraction
    [InlineData("00:00:08", 8_000)]
    public void Board_time_is_hours_minutes_seconds_with_a_fraction(string text, long expectedMs)
    {
        Assert.Equal(expectedMs, RaceNetTime.ParseBoardTime(text));
    }

    [Theory]
    [InlineData("00:56:676", 56_676)]
    [InlineData("01:32:521", 92_521)]
    public void Split_time_is_minutes_seconds_milliseconds(string text, long expectedMs)
    {
        Assert.Equal(expectedMs, RaceNetTime.ParseSplitTime(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("00:61:00")]
    public void Unreadable_time_is_null(string? text)
    {
        Assert.Null(RaceNetTime.ParseBoardTime(text));
        Assert.Null(RaceNetTime.ParseSplitTime(text));
    }
}
