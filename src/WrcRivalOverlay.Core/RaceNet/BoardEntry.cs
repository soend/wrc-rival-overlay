using System.Collections.Generic;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>One driver's line on a board. All times are whole milliseconds.</summary>
    public sealed class BoardEntry
    {
        public BoardEntry(string displayName, string? wrcPlayerId, string? leaderboardId, int rank,
            long timeMs, long timeAccumulatedMs, long timePenaltyMs, bool isPlayerEntry, IReadOnlyList<long>? splits = null)
        {
            Splits = splits;
            DisplayName = displayName;
            WrcPlayerId = wrcPlayerId;
            LeaderboardId = leaderboardId;
            Rank = rank;
            TimeMs = timeMs;
            TimeAccumulatedMs = timeAccumulatedMs;
            TimePenaltyMs = timePenaltyMs;
            IsPlayerEntry = isPlayerEntry;
        }

        public string DisplayName { get; }

        /// <summary>Null on the penalty-only entries RaceNet adds for a stage a driver did not drive.</summary>
        public string? WrcPlayerId { get; }

        public string? LeaderboardId { get; }

        public int Rank { get; }

        /// <summary>The stage time. It includes <see cref="TimePenaltyMs"/>.</summary>
        public long TimeMs { get; }

        /// <summary>The rally total after this stage.</summary>
        public long TimeAccumulatedMs { get; }

        public long TimePenaltyMs { get; }

        /// <summary>True on the signed-in account's own entry.</summary>
        public bool IsPlayerEntry { get; }

        /// <summary>
        /// The split durations, on boards that carry them. A Time Trial board does, and they sum to <see cref="TimeMs"/>.
        /// A club board does not, so this is null there and the splits come from the ghost call.
        /// </summary>
        public IReadOnlyList<long>? Splits { get; }
    }
}
