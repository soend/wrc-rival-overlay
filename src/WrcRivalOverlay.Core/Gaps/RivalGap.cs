using WrcRivalOverlay.Core.Rivals;

namespace WrcRivalOverlay.Core.Gaps
{
    /// <summary>The Driver's gaps to one rival. A gap is the Driver's time minus the rival's, so negative means the Driver is ahead.</summary>
    public sealed class RivalGap
    {
        public RivalGap(Rival rival, long? stageGapMs, long overallGapMs)
        {
            Rival = rival;
            StageGapMs = stageGapMs;
            OverallGapMs = overallGapMs;
        }

        public Rival Rival { get; }

        /// <summary>Blank (null) before the first split, and while the rival's splits are not usable.</summary>
        public long? StageGapMs { get; }

        /// <summary>The going-in difference plus the stage gap, or the going-in difference alone while the stage gap is blank.</summary>
        public long OverallGapMs { get; }
    }
}
