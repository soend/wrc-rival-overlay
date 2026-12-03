using System;
using System.Globalization;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>
    /// Reads RaceNet's two time formats into whole milliseconds. Both return null for text they cannot read,
    /// because the API is unofficial and can change without notice.
    /// </summary>
    public static class RaceNetTime
    {
        private static readonly string[] BoardTimeFormats = { @"hh\:mm\:ss\.FFFFFFF", @"hh\:mm\:ss" };

        /// <summary>Board times such as <c>00:07:44.5240000</c> or <c>00:37:23</c>: hours, minutes, seconds and an optional fraction.</summary>
        public static long? ParseBoardTime(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            if (!TimeSpan.TryParseExact(text, BoardTimeFormats, CultureInfo.InvariantCulture, out var time))
                return null;
            return (long)Math.Round(time.Ticks / (double)TimeSpan.TicksPerMillisecond, MidpointRounding.AwayFromZero);
        }

        /// <summary>Split times from <c>sectorTimes</c>, such as <c>00:56:676</c>: minutes, seconds, milliseconds.</summary>
        public static long? ParseSplitTime(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            var parts = text!.Split(':');
            if (parts.Length != 3
                || parts[1].Length != 2 || parts[2].Length != 3
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var millis)
                || seconds > 59)
                return null;
            return (minutes * 60L + seconds) * 1000 + millis;
        }
    }
}
