using System;

namespace WrcRivalOverlay.Plugin.Logic
{
    /// <summary>
    /// When the background renewal runs next. RaceNet's access token lasts 4 hours and its refresh token 24 hours from
    /// issue, and each renewal issues a new refresh token. Renewing every 3 hours keeps both alive for as long as SimHub
    /// runs, and keeps the on-demand renewal out of a stage. A failure that might pass, such as no network, is retried
    /// after 1, 2, 5 and 10 minutes, then every 15.
    /// </summary>
    public sealed class RenewalSchedule
    {
        public static readonly TimeSpan Interval = TimeSpan.FromHours(3);

        /// <summary>A refresh token about to lapse is renewed this long before its expiry, whatever the interval says.</summary>
        public static readonly TimeSpan BeforeExpiry = TimeSpan.FromHours(1);

        private static readonly TimeSpan[] Retries =
        {
            TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(15),
        };

        private static readonly TimeSpan Soonest = TimeSpan.FromMinutes(1);

        /// <summary>When the next renewal is due, or null when none is planned.</summary>
        public DateTimeOffset? NextAt { get; private set; }

        /// <summary>Failures in a row since the last good renewal.</summary>
        public int Failures { get; private set; }

        public bool IsDue(DateTimeOffset now) => NextAt != null && now >= NextAt;

        /// <param name="refreshExpiresAt">The new refresh token's expiry when it can be read.</param>
        public void Renewed(DateTimeOffset at, DateTimeOffset? refreshExpiresAt)
        {
            Failures = 0;
            var next = at + Interval;
            if (refreshExpiresAt != null && refreshExpiresAt.Value - BeforeExpiry < next)
                next = refreshExpiresAt.Value - BeforeExpiry;
            NextAt = next < at + Soonest ? at + Soonest : next;
        }

        /// <summary>A failure that might pass. Returns the wait until the retry.</summary>
        public TimeSpan Failed(DateTimeOffset at)
        {
            var wait = Retries[Math.Min(Failures, Retries.Length - 1)];
            Failures++;
            NextAt = at + wait;
            return wait;
        }

        public void Stop()
        {
            NextAt = null;
            Failures = 0;
        }
    }
}
