namespace WrcRivalOverlay.Core.Telemetry
{
    /// <summary>
    /// One reading of the game's <c>SessionUpdate</c> packet, with only the channels the core uses. The plugin copies
    /// these from SimHub on every data update and the replay host reads them from a recording. Times are seconds.
    /// </summary>
    public sealed class TelemetrySample
    {
        /// <summary>The packet id of the session's <c>SessionStart</c> packet. A new value means a fresh run. Null when unknown.</summary>
        public long? SessionStartUid { get; set; }

        /// <summary>The packet's own id. A sample with the same id as the one before repeats it.</summary>
        public long PacketUid { get; set; }

        /// <summary>7 means clubs, 0 means Time Trial.</summary>
        public int GameMode { get; set; }

        public bool Shakedown { get; set; }

        /// <summary>Equals RaceNet's <c>routeID</c>.</summary>
        public int RouteId { get; set; }

        public int VehicleClassId { get; set; }

        /// <summary>The stage clock. It falls back to zero on a fresh run.</summary>
        public double StageCurrentTime { get; set; }

        /// <summary>0 to 1 along the stage. It starts a little below 0 and ends a little above 1.</summary>
        public double StageProgress { get; set; }

        /// <summary>The duration of the split just completed. It can hold a value from an earlier run until the first split.</summary>
        public double StagePreviousSplitTime { get; set; }

        /// <summary>0 running, 1 finished, 3 terminal damage, 4 retired, 5 disqualified.</summary>
        public int StageResultStatus { get; set; }

        /// <summary>The Driver's stage time once finished. While running it follows the stage clock.</summary>
        public double StageResultTime { get; set; }

        public const int ClubsMode = 7;

        public const int TimeTrialMode = 0;
    }
}
