using System;
using System.Collections.Generic;

namespace WrcRivalOverlay.Core.Telemetry
{
    /// <summary>Something the Driver did on a stage, derived from telemetry by <see cref="StageEventDeriver"/>.</summary>
    public abstract class StageEvent
    {
    }

    /// <summary>
    /// A fresh run began: a new session start, or the stage clock falling back. A restart looks the same.
    /// The first sample ever seen also starts a run.
    /// </summary>
    public sealed class StageStarted : StageEvent
    {
        public StageStarted(int gameMode, bool shakedown, int routeId, int vehicleClassId, bool joinedPartWay = false)
        {
            GameMode = gameMode;
            Shakedown = shakedown;
            RouteId = routeId;
            VehicleClassId = vehicleClassId;
            JoinedPartWay = joinedPartWay;
        }

        /// <summary>
        /// The first sample ever seen had the stage clock already running, so the splits passed before it are
        /// unknown and later ones cannot be numbered. The tower does not follow such a run.
        /// </summary>
        public bool JoinedPartWay { get; }

        public int GameMode { get; }

        public bool Shakedown { get; }

        public int RouteId { get; }

        public int VehicleClassId { get; }

        /// <summary>A club rally stage: clubs mode and not a shakedown.</summary>
        public bool IsClubStage => GameMode == TelemetrySample.ClubsMode && !Shakedown;

        /// <summary>
        /// A Time Trial run, which the tower follows when the Time Trial setting is on. A blank game mode also reads
        /// as 0, so a run counts only with a route.
        /// </summary>
        public bool IsTimeTrial => GameMode == TelemetrySample.TimeTrialMode && !Shakedown && RouteId > 0;
    }

    /// <summary>The Driver crossed split <see cref="Split"/> of N, counting from 1. The finish is reported as <see cref="StageFinished"/>, not as split N.</summary>
    public sealed class SplitCrossed : StageEvent
    {
        public SplitCrossed(int split, long durationMs)
        {
            Split = split;
            DurationMs = durationMs;
        }

        public int Split { get; }

        /// <summary>The time since the previous split as the game reported it, in whole milliseconds.</summary>
        public long DurationMs { get; }
    }

    /// <summary>The run finished. <see cref="StageTimeMs"/> is <c>stage_result_time</c>.</summary>
    public sealed class StageFinished : StageEvent
    {
        public StageFinished(long stageTimeMs, IReadOnlyList<long>? gameSplitsMs = null)
        {
            StageTimeMs = stageTimeMs;
            GameSplitsMs = gameSplitsMs ?? Array.Empty<long>();
        }

        public long StageTimeMs { get; }

        /// <summary>
        /// Every split time the game sent in the run, in order, including the last one sent with the finish. Taken
        /// whether or not N is known. On a stage the game timed in full they add up to <see cref="StageTimeMs"/>.
        /// </summary>
        public IReadOnlyList<long> GameSplitsMs { get; }
    }

    /// <summary>The run ended without a finish: terminal damage (3), retired (4) or disqualified (5).</summary>
    public sealed class StageRetired : StageEvent
    {
        public StageRetired(int resultStatus)
        {
            ResultStatus = resultStatus;
        }

        public int ResultStatus { get; }
    }
}
