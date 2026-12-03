using System;
using System.Collections.Generic;
using System.Linq;
using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.RaceNet;

namespace WrcRivalOverlay.Core.Rivals
{
    /// <summary>Picks the rivals for a stage from the boards and splits held when the pick is made.</summary>
    public static class RivalSelection
    {
        /// <summary>
        /// On a rally's first stage: the fastest <c>2 x rivalsPerSide</c> eligible drivers on the stage, fastest first.
        /// </summary>
        public static IReadOnlyList<Rival> PickOnFirstStage(Board stageResults, string? driverId, HeldSplits splits, int rivalsPerSide) =>
            stageResults.Entries
                .Where(e => IsEligible(e, driverId, splits))
                .OrderBy(e => e.TimeMs)
                .Take(2 * rivalsPerSide)
                .Select(e => new Rival(e.DisplayName, e.WrcPlayerId!, e.TimeMs, 0))
                .ToList();

        /// <summary>
        /// On any later stage: walking outward from the Driver's place in the standings going in,
        /// <paramref name="rivalsPerSide"/> eligible drivers ahead and as many behind, in standings order.
        /// </summary>
        public static IReadOnlyList<Rival> PickAfterPreviousStage(Board goingInStandings, Board stageResults, string? driverId,
            HeldSplits splits, int rivalsPerSide) =>
            PickAfterPreviousStage(Field.AfterStage(goingInStandings, driverId), stageResults, splits, rivalsPerSide);

        /// <summary>
        /// On any later stage: walking outward from the Driver's place in the field,
        /// <paramref name="rivalsPerSide"/> eligible drivers ahead and as many behind, in place order.
        /// </summary>
        public static IReadOnlyList<Rival> PickAfterPreviousStage(Field field, Board stageResults, HeldSplits splits, int rivalsPerSide)
        {
            var standings = field.Ordered;
            var driverId = field.DriverId;
            var driverPlace = standings.ToList().FindIndex(e => e.WrcPlayerId == driverId);
            if (driverPlace < 0 || driverId == null)
                driverPlace = standings.Count; // Not in the field, so below everyone in it.

            // Nearest first on both sides.
            var ahead = Enumerable.Range(0, driverPlace).Reverse()
                .Select(i => standings[i])
                .Where(e => IsEligible(stageResults.Find(e.WrcPlayerId), driverId, splits))
                .ToList();
            var behind = Enumerable.Range(driverPlace + 1, Math.Max(0, standings.Count - driverPlace - 1))
                .Select(i => standings[i])
                .Where(e => IsEligible(stageResults.Find(e.WrcPlayerId), driverId, splits))
                .ToList();

            // When one side runs out, the other side fills in.
            var takeAhead = Math.Min(ahead.Count, Math.Max(rivalsPerSide, 2 * rivalsPerSide - behind.Count));
            var takeBehind = Math.Min(behind.Count, 2 * rivalsPerSide - takeAhead);

            return ahead.Take(takeAhead).Reverse().Concat(behind.Take(takeBehind))
                .Select(e => new Rival(e.DisplayName, e.WrcPlayerId!, stageResults.Find(e.WrcPlayerId)!.TimeMs, e.TimeAccumulatedMs))
                .ToList();
        }

        /// <summary>
        /// In a Time Trial: the drivers nearest the Driver's own best on the board, <paramref name="rivalsPerSide"/>
        /// faster and as many slower, filled from the other side when one runs out. A Driver with no time on the
        /// board sits below everyone on it, so the slowest are picked. A driver whose entry has no splits is skipped.
        /// </summary>
        public static IReadOnlyList<Rival> PickOnTimeTrialBoard(Board board, int rivalsPerSide) =>
            PickOnTimeTrialBoard(Field.TimeTrial(board), board, rivalsPerSide);

        /// <summary>As <see cref="PickOnTimeTrialBoard(Board, int)"/>, placed by a field already made from the board.</summary>
        public static IReadOnlyList<Rival> PickOnTimeTrialBoard(Field field, Board board, int rivalsPerSide) =>
            // There is no rally total in a Time Trial, so nobody carries a time going in.
            PickAfterPreviousStage(field, board, SplitsOn(board), rivalsPerSide)
                .Select(r => new Rival(r.DisplayName, r.WrcPlayerId, r.StageTimeMs, 0))
                .ToList();

        /// <summary>The splits a Time Trial board carries, with a driver whose entry has none marked as known without.</summary>
        public static HeldSplits SplitsOn(Board board)
        {
            var splits = new HeldSplits();
            foreach (var entry in board.Entries.Where(e => e.WrcPlayerId != null && !e.IsPlayerEntry))
                splits.Add(entry.WrcPlayerId!, entry.Splits);
            return splits;
        }

        private static bool IsEligible(BoardEntry? stageEntry, string? driverId, HeldSplits splits) =>
            stageEntry?.WrcPlayerId != null
            && stageEntry.WrcPlayerId != driverId
            && !splits.IsKnownWithout(stageEntry.WrcPlayerId);
    }
}
