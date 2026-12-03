using System;
using System.Threading;
using System.Threading.Tasks;

namespace WrcRivalOverlay.Core.Time
{
    /// <summary>
    /// The core's only source of time. Every wait in the core goes through <see cref="Delay"/>,
    /// so tests and the replay host can run time-dependent rules without real sleeps.
    /// </summary>
    public interface IClock
    {
        DateTimeOffset UtcNow { get; }

        Task Delay(TimeSpan duration, CancellationToken cancellationToken);
    }

    /// <summary>The wall clock.</summary>
    public sealed class SystemClock : IClock
    {
        public static readonly SystemClock Instance = new SystemClock();

        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

        public Task Delay(TimeSpan duration, CancellationToken cancellationToken) =>
            duration <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(duration, cancellationToken);
    }
}
