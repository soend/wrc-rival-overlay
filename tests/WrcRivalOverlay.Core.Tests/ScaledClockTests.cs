using System.Diagnostics;
using WrcRivalOverlay.Replay;

namespace WrcRivalOverlay.Core.Tests;

public class ScaledClockTests
{
    [Fact]
    public async Task A_wait_and_the_time_both_run_at_the_replay_speed()
    {
        var origin = new DateTimeOffset(2026, 10, 16, 12, 23, 0, TimeSpan.Zero);
        var clock = new ScaledClock(50, origin);
        var real = Stopwatch.StartNew();

        await clock.Delay(TimeSpan.FromSeconds(5), CancellationToken.None);

        // Five seconds at 50 times is 100 ms of wall time. A busy CI runner can stall for a second, and an unscaled
        // wait would still take 5 s.
        Assert.InRange(real.Elapsed, TimeSpan.FromMilliseconds(95), TimeSpan.FromMilliseconds(2500));
        // A timer can fire a few milliseconds early, which at 50 times is a tenth of a second of clock time.
        Assert.InRange(clock.UtcNow - origin, TimeSpan.FromSeconds(4.9), TimeSpan.FromSeconds(50 * real.Elapsed.TotalSeconds + 0.1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_speed_of_zero_or_less_is_refused(double speed)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScaledClock(speed, DateTimeOffset.UtcNow));
    }
}
