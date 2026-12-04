using System;
using System.Collections.Generic;
using System.Linq;
using WrcRivalOverlay.Core.Rivals;

namespace WrcRivalOverlay.Core.Gaps
{
    /// <summary>
    /// The Driver's run on one stage compared against the rivals picked for it. Gaps change only when the Driver
    /// crosses a split or finishes. All times are whole milliseconds.
    /// </summary>
    public sealed class StageComparison
    {
        private readonly IReadOnlyList<Rival> _rivals;
        private readonly int _splitsTotal;
        private readonly long _driverGoingInMs;
        private readonly List<long> _driverSplits = new List<long>();
        private long? _driverStageTimeMs;

        // Rival splits in use for the gaps, and those that arrived since the last split and wait for the next one.
        private readonly Dictionary<string, IReadOnlyList<long>> _rivalSplits = new Dictionary<string, IReadOnlyList<long>>();
        private readonly Dictionary<string, IReadOnlyList<long>> _waitingSplits = new Dictionary<string, IReadOnlyList<long>>();

        /// <param name="rivals">The rivals, fixed until the finish.</param>
        /// <param name="splits">The rival splits held now. Later ones come through <see cref="RivalSplitsArrived"/>.</param>
        /// <param name="splitsTotal">N, the number of splits on this stage.</param>
        /// <param name="driverGoingInMs">The Driver's rally total after the previous stage. Zero on the first stage.</param>
        public StageComparison(IReadOnlyList<Rival> rivals, HeldSplits splits, int splitsTotal, long driverGoingInMs)
        {
            _rivals = rivals;
            _splitsTotal = splitsTotal;
            _driverGoingInMs = driverGoingInMs;
            foreach (var rival in rivals)
            {
                var held = splits.Get(rival.WrcPlayerId);
                if (held != null)
                    _rivalSplits[rival.WrcPlayerId] = held;
            }
        }

        /// <summary>The Driver's rally total after the previous stage.</summary>
        public long DriverGoingInMs => _driverGoingInMs;

        public bool IsFinished => _driverStageTimeMs != null;

        /// <summary>True once any rival's splits are in use. Until then there is nothing to compare against.</summary>
        public bool HasRivalSplits => _rivalSplits.Count > 0;

        /// <summary>How many splits the Driver has crossed. The finish counts as the last one.</summary>
        public int SplitsDone => IsFinished ? _splitsTotal : _driverSplits.Count;

        /// <summary>The Driver's cumulative time at the last split, or the stage time after the finish. Null before the first split.</summary>
        public long? DriverTimeMs => _driverStageTimeMs ?? (_driverSplits.Count == 0 ? (long?)null : _driverSplits.Sum());

        /// <summary>One gap per rival, in the order the rivals were given.</summary>
        public IReadOnlyList<RivalGap> Gaps => _rivals.Select(GapTo).ToList();

        /// <summary>
        /// The Driver's projected stage time: for each rival with a stage gap, that rival's stage time scaled by the
        /// Driver's pace against them so far. The median of those, rounded to the millisecond. Null while no rival has a
        /// stage gap. At the finish every projection is the Driver's own time.
        /// </summary>
        public long? ProjectedStageTimeMs
        {
            get
            {
                var driverMs = DriverTimeMs;
                if (driverMs == null)
                    return null;
                // A rival's time to here is the Driver's minus the gap. Keeping the same pace ratio to the end gives
                // rival stage time x Driver time / rival time, so a slower rival does not make the Driver slower.
                // The median keeps one rival who lost time early, or took a penalty late, from dragging the rest.
                var projections = Gaps.Where(g => g.StageGapMs != null)
                    .Select(g => (double)g.Rival.StageTimeMs * driverMs.Value / (driverMs.Value - g.StageGapMs!.Value))
                    .OrderBy(p => p)
                    .ToList();
                if (projections.Count == 0)
                    return null;
                var mid = projections.Count / 2;
                var median = projections.Count % 2 == 1 ? projections[mid] : (projections[mid - 1] + projections[mid]) / 2;
                return (long)Math.Round(median, MidpointRounding.AwayFromZero);
            }
        }

        /// <summary>
        /// True when the rival's splits are in use for the gaps. A rival whose splits have not arrived, or arrived since
        /// the last split, is not shown on the tower yet.
        /// </summary>
        public bool UsesSplitsOf(string wrcPlayerId) => _rivalSplits.ContainsKey(wrcPlayerId);

        /// <summary>The Driver crossed the next split, taking <paramref name="durationMs"/> since the previous one.</summary>
        public void SplitCrossed(long durationMs)
        {
            _driverSplits.Add(durationMs);
            UseWaitingSplits();
        }

        /// <summary>
        /// A rival's splits came in after the comparison started. Before the Driver's first split there are no stage
        /// gaps yet, so they are used at once. After it, the first rival splits to arrive are used at once, filled for
        /// the splits already passed, and any later ones wait for the next split, so gaps only change there.
        /// </summary>
        public void RivalSplitsArrived(string wrcPlayerId, IReadOnlyList<long>? durations)
        {
            if (durations == null || durations.Count == 0 || _rivals.All(r => r.WrcPlayerId != wrcPlayerId))
                return;
            if (HasRivalSplits && _driverSplits.Count > 0)
                _waitingSplits[wrcPlayerId] = durations;
            else
                _rivalSplits[wrcPlayerId] = durations;
        }

        /// <summary>
        /// The Driver finished in <paramref name="stageTimeMs"/>, first from <c>stage_result_time</c>.
        /// Call it again with the time from the Driver's own board entry if RaceNet's differs.
        /// </summary>
        public void Finished(long stageTimeMs)
        {
            _driverStageTimeMs = stageTimeMs;
            UseWaitingSplits(); // The finish is the last split.
        }

        private void UseWaitingSplits()
        {
            foreach (var waiting in _waitingSplits)
                _rivalSplits[waiting.Key] = waiting.Value;
            _waitingSplits.Clear();
        }

        private RivalGap GapTo(Rival rival)
        {
            var goingIn = _driverGoingInMs - rival.GoingInTimeMs;
            var stageGap = StageGapTo(rival);
            return new RivalGap(rival, stageGap, goingIn + (stageGap ?? 0));
        }

        private long? StageGapTo(Rival rival)
        {
            // The finish is the last split. A rival's split durations sum to their board time, so the
            // board time is used here and needs no splits.
            if (_driverStageTimeMs != null)
                return _driverStageTimeMs.Value - rival.StageTimeMs;

            var k = _driverSplits.Count;
            if (k == 0 || !_rivalSplits.TryGetValue(rival.WrcPlayerId, out var rivalSplits) || rivalSplits.Count != _splitsTotal)
                return null;
            return _driverSplits.Sum() - rivalSplits.Take(k).Sum();
        }
    }
}
