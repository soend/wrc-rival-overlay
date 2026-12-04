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
                events.Add(new StageStarted(sample.GameMode, sample.Shakedown, sample.RouteId, sample.VehicleClassId));
            }

            var reading = new Reading(sample, countsForSplits: !_ended);
            _run.Add(reading);
            if (reading.CountsForSplits)
                _splits?.Add(reading, events);

            // Only a change of status counts, so a run first seen already finished reports nothing.
            if (!_ended && previous != null && sample.StageResultStatus != previous.StageResultStatus && _run.Count > 1)
            {
                if (sample.StageResultStatus == StatusFinished)
                {
                    _ended = true;
                    events.Add(new StageFinished(Milliseconds(sample.StageResultTime)));
                }
                else if (sample.StageResultStatus >= 3 && sample.StageResultStatus <= 5)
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

        private static bool IsFreshRun(TelemetrySample previous, TelemetrySample sample) =>
            (sample.SessionStartUid != null && previous.SessionStartUid != null && sample.SessionStartUid != previous.SessionStartUid)
            || sample.StageCurrentTime < previous.StageCurrentTime;

        internal static long Milliseconds(double seconds) => (long)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero);

        private sealed class Reading
        {
            public Reading(TelemetrySample sample, bool countsForSplits)
            {
                CountsForSplits = countsForSplits;
                Progress = sample.StageProgress;
                ClockMs = Milliseconds(sample.StageCurrentTime);
                PreviousSplitMs = Milliseconds(sample.StagePreviousSplitTime);
            }

            public double Progress { get; }

            public long ClockMs { get; }

            public long PreviousSplitMs { get; }

            /// <summary>False once the run has finished or retired.</summary>
            public bool CountsForSplits { get; }
        }

        /// <summary>
        /// Finds splits 1 to N-1 in one run. A split is crossed when progress reaches k/N. Its duration is the new value
        /// of <c>stage_previous_split_time</c>, which the game sets a packet or so later. A value held before the
        /// crossing never counts, which covers the stale value some runs start with. If no new value comes within one
        /// second of stage time after the crossing, the duration comes from the stage clock at the crossing. The game
        /// took 3 to 5 packets in the November 2026 test recording, so a wait counted in packets is too short.
        /// </summary>
        private sealed class SplitTracker
        {
            private const long WaitMs = 1000;

            private long? _lastSeenSplitMs;
            private int _crossed;
            private long _cumulativeMs;

            // A crossing waiting for its duration, and the stage clock at the crossing.
            private bool _waiting;
            private long _clockAtCrossingMs;

            public SplitTracker(int splitsTotal)
            {
                SplitsTotal = splitsTotal;
            }

            public int SplitsTotal { get; }

            public void Add(Reading reading, List<StageEvent> events)
            {
                var changed = _lastSeenSplitMs != null && reading.PreviousSplitMs != _lastSeenSplitMs && reading.PreviousSplitMs > 0;
                _lastSeenSplitMs = reading.PreviousSplitMs;

                if (_waiting)
                {
                    if (changed)
                        Report(reading.PreviousSplitMs, fromStageClock: false, events);
                    else if (reading.ClockMs - _clockAtCrossingMs >= WaitMs)
                        Report(_clockAtCrossingMs - _cumulativeMs, fromStageClock: true, events);
                    return;
                }

                if (_crossed + 1 < SplitsTotal && reading.Progress >= (double)(_crossed + 1) / SplitsTotal)
                {
                    _clockAtCrossingMs = reading.ClockMs;
                    _waiting = true;
                    if (changed)
                        Report(reading.PreviousSplitMs, fromStageClock: false, events);
                }
            }

            private void Report(long durationMs, bool fromStageClock, List<StageEvent> events)
            {
                _crossed++;
                _cumulativeMs += durationMs;
                _waiting = false;
                events.Add(new SplitCrossed(_crossed, durationMs, fromStageClock));
            }
        }
    }
}
