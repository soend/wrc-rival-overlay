using System;
using System.Collections.Generic;

namespace WrcRivalOverlay.Core.Telemetry
{
    /// <summary>
    /// Turns telemetry samples into stage events, as the spec's "Telemetry in" section describes. Samples that repeat
    /// the previous packet are skipped. Splits need N, the stage's split count from the rivals' RaceNet results, which
    /// often arrives after the run has begun, so the run's samples are kept and replayed once N is set.
    /// </summary>
    public sealed class StageEventDeriver
    {
        private const int StatusFinished = 1;

        private static readonly StageEvent[] None = Array.Empty<StageEvent>();

        private TelemetrySample? _previous;

        // The current run.
        private readonly List<Reading> _run = new List<Reading>();
        private bool _ended;
        private SplitTracker? _splits;
        private readonly List<long> _gameSplits = new List<long>();

        /// <summary>Every split time the game has sent in the current run so far, as <see cref="StageFinished.GameSplitsMs"/> has them.</summary>
        public IReadOnlyList<long> GameSplitsMs => _gameSplits;

        /// <summary>N for the current run, or null until <see cref="SetSplitsTotal"/> is called.</summary>
        public int? SplitsTotal => _splits?.SplitsTotal;

        /// <summary>Takes the next sample and returns what it shows happened, in order. Usually nothing.</summary>
        public IReadOnlyList<StageEvent> Push(TelemetrySample sample)
        {
            var previous = _previous;
            if (previous != null && previous.PacketUid == sample.PacketUid)
                return None;
            _previous = sample;

            var events = new List<StageEvent>();
            if (previous == null || IsFreshRun(previous, sample))
            {
                _run.Clear();
                _ended = false;
                _splits = null;
                _gameSplits.Clear();
                var joinedPartWay = previous == null && sample.StageCurrentTime > 0;
                events.Add(new StageStarted(sample.GameMode, sample.Shakedown, sample.RouteId, sample.VehicleClassId, joinedPartWay));
            }

            // The packet that ends the run carries the last split's time, which is split N, the finish.
            var reading = new Reading(sample, countsForSplits: !_ended && !IsEnd(sample.StageResultStatus));
            if (!_ended && _run.Count > 0 && reading.PreviousSplitMs > 0 && reading.PreviousSplitMs != _run[_run.Count - 1].PreviousSplitMs)
                _gameSplits.Add(reading.PreviousSplitMs);
            _run.Add(reading);
            if (reading.CountsForSplits)
                _splits?.Add(reading, events);

            // Only a change of status counts, so a run first seen already finished reports nothing.
            if (!_ended && previous != null && sample.StageResultStatus != previous.StageResultStatus && _run.Count > 1)
            {
                if (sample.StageResultStatus == StatusFinished)
                {
                    _ended = true;
                    events.Add(new StageFinished(Milliseconds(sample.StageResultTime), _gameSplits.ToArray()));
                }
                else if (IsEnd(sample.StageResultStatus))
                {
                    _ended = true;
                    events.Add(new StageRetired(sample.StageResultStatus));
                }
            }
            return events;
        }

        /// <summary>
        /// Forgets N for the current run but keeps its samples, so the next <see cref="SetSplitsTotal"/> replays the
        /// splits passed again. For when the stage is searched again mid-run and a new comparison starts from nothing.
        /// </summary>
        public void ForgetSplitsTotal() => _splits = null;

        /// <summary>
        /// Sets N for the current run and returns the splits the run has already passed, in order. Later splits come
        /// from <see cref="Push"/>. A second call for the same run changes nothing and returns nothing.
        /// </summary>
        public IReadOnlyList<StageEvent> SetSplitsTotal(int splitsTotal)
        {
            if (_splits != null || splitsTotal < 1)
                return None;
            _splits = new SplitTracker(splitsTotal);
            var events = new List<StageEvent>();
            foreach (var reading in _run)
            {
                if (reading.CountsForSplits)
                    _splits.Add(reading, events);
            }
            return events;
        }

        private static bool IsEnd(int status) => status == StatusFinished || (status >= 3 && status <= 5);

        private static bool IsFreshRun(TelemetrySample previous, TelemetrySample sample) =>
            (sample.SessionStartUid != null && previous.SessionStartUid != null && sample.SessionStartUid != previous.SessionStartUid)
            || sample.StageCurrentTime < previous.StageCurrentTime;

        internal static long Milliseconds(double seconds) => (long)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero);

        private sealed class Reading
        {
            public Reading(TelemetrySample sample, bool countsForSplits)
            {
                CountsForSplits = countsForSplits;
                PreviousSplitMs = Milliseconds(sample.StagePreviousSplitTime);
            }

            public long PreviousSplitMs { get; }

            /// <summary>False once the run has finished or retired.</summary>
            public bool CountsForSplits { get; }
        }

        /// <summary>
        /// Finds splits 1 to N-1 in one run. Split k is the k-th new value of <c>stage_previous_split_time</c> the game
        /// sends after the run's first packet, and that value is its duration. Nothing else marks a split: where the
        /// game's split points sit along <c>stage_progress</c> varies by stage, so progress is never used, and a split
        /// the game sends no time for is not reported. The value held in the run's first packet never counts, which
        /// covers the stale value some runs start with.
        /// </summary>
        private sealed class SplitTracker
        {
            private long? _lastSeenSplitMs;
            private int _crossed;

            public SplitTracker(int splitsTotal)
            {
                SplitsTotal = splitsTotal;
            }

            public int SplitsTotal { get; }

            public void Add(Reading reading, List<StageEvent> events)
            {
                var changed = _lastSeenSplitMs != null && reading.PreviousSplitMs != _lastSeenSplitMs && reading.PreviousSplitMs > 0;
                _lastSeenSplitMs = reading.PreviousSplitMs;
                if (!changed || _crossed + 1 >= SplitsTotal)
                    return;
                _crossed++;
                events.Add(new SplitCrossed(_crossed, reading.PreviousSplitMs));
            }
        }
    }
}
