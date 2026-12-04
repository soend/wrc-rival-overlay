namespace WrcRivalOverlay.Core.Gaps
{
    /// <summary>What the tower's rows are sorted by in a club rally.</summary>
    public enum TowerOrder
    {
        /// <summary>The overall gap, so the rows follow the rally.</summary>
        RallyTime,

        /// <summary>
        /// The stage gap, so the rows follow the current stage. Each row keeps its driver's own place going in.
        /// Only differs from rally time on a club rally stage after the first.
        /// </summary>
        StageTime,
    }
}
