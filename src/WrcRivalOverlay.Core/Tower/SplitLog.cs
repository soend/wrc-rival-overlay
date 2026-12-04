using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WrcRivalOverlay.Core.Tower
{
    /// <summary>
    /// The lines the tower logs about the Driver's split times: each one the game sends, a check at the finish that
    /// they add up to the result, and, while RaceNet data is saved, a comparison with the splits RaceNet lists. They
    /// are there to catch the game or RaceNet timing a stage differently from what the tower expects.
    /// </summary>
    internal static class SplitLog
    {
        public static string SplitSent(string label, int count, long durationMs) =>
            $"{label}: split time {count} from the game is {Time(durationMs)}";

        public static IEnumerable<string> AtFinish(string label, long resultMs, IReadOnlyList<long> gameSplitsMs, int splitsTotal)
        {
            var sum = gameSplitsMs.Sum();
            if (sum == resultMs)
                yield return $"{label}: finished in {Time(resultMs)}, and the game's {gameSplitsMs.Count} split times add up to it";
            else
                yield return $"Warning: {label}: the game's {gameSplitsMs.Count} split times add up to {Time(sum)}, but its result is {Time(resultMs)}";
            if (splitsTotal > 0 && gameSplitsMs.Count != splitsTotal)
                yield return $"Warning: {label}: the game sent {gameSplitsMs.Count} split times, but RaceNet has {splitsTotal} splits for this stage";
        }

        public static string AgainstRaceNet(string label, IReadOnlyList<long> gameSplitsMs, IReadOnlyList<long> raceNetMs) =>
            gameSplitsMs.SequenceEqual(raceNetMs)
                ? $"{label}: your split times match RaceNet's"
                : $"Warning: {label}: your split times differ from RaceNet's. The game: {List(gameSplitsMs)}. RaceNet: {List(raceNetMs)}";

        private static string List(IEnumerable<long> times) => string.Join(", ", times.Select(Time));

        /// <summary>m:ss.fff, or h:mm:ss.fff from an hour.</summary>
        public static string Time(long ms)
        {
            var t = TimeSpan.FromMilliseconds(ms);
            var format = t.TotalHours >= 1 ? @"h\:mm\:ss\.fff" : @"m\:ss\.fff";
            return t.ToString(format, CultureInfo.InvariantCulture);
        }
    }
}
