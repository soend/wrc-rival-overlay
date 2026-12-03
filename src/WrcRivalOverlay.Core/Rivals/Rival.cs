namespace WrcRivalOverlay.Core.Rivals
{
    /// <summary>A driver the Driver is compared against on the current stage. Times are whole milliseconds.</summary>
    public sealed class Rival
    {
        public Rival(string displayName, string wrcPlayerId, long stageTimeMs, long goingInTimeMs)
        {
            DisplayName = displayName;
            WrcPlayerId = wrcPlayerId;
            StageTimeMs = stageTimeMs;
            GoingInTimeMs = goingInTimeMs;
        }

        public string DisplayName { get; }

        public string WrcPlayerId { get; }

        /// <summary>The rival's finished time on the current stage, from the stage board.</summary>
        public long StageTimeMs { get; }

        /// <summary>The rival's rally total after the previous stage. Zero on the first stage.</summary>
        public long GoingInTimeMs { get; }
    }
}
