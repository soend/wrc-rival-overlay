using System.Diagnostics;
using WrcRivalOverlay.Core.Time;

namespace WrcRivalOverlay.Replay;

/// <summary>
/// A clock that runs <see cref="Speed"/> times faster than the wall clock, so the result hold, RaceNet's request
/// spacing and retry waits all shrink with the replay speed.
/// </summary>
public sealed class ScaledClock : IClock
{
    private readonly DateTimeOffset _origin;
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();

    public ScaledClock(double speed, DateTimeOffset origin)
    {
        if (!(speed > 0))
            throw new ArgumentOutOfRangeException(nameof(speed), speed, "The speed must be above zero.");
        Speed = speed;
        _origin = origin;
    }

    public double Speed { get; }

    public DateTimeOffset UtcNow => _origin + TimeSpan.FromTicks((long)(_elapsed.Elapsed.Ticks * Speed));

    public Task Delay(TimeSpan duration, CancellationToken cancellationToken)
    {
        var real = TimeSpan.FromTicks((long)(duration.Ticks / Speed));
        return real <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(real, cancellationToken);
    }

    /// <summary>The wall-clock time that <paramref name="duration"/> on this clock takes.</summary>
    public TimeSpan ToReal(TimeSpan duration) => TimeSpan.FromTicks((long)(duration.Ticks / Speed));
}
