using System;
using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.Overlay;

namespace WrcRivalOverlay.Core.Tower
{
    /// <summary>Which RaceNet board a Time Trial run is compared against.</summary>
    public enum TimeTrialBoard
    {
        /// <summary>The Driver's RaceNet friends.</summary>
        Friends,

        /// <summary>Every player, as one page of 20 around the Driver's own best.</summary>
        Everyone,
    }

    /// <summary>The settings the tower reads, with the spec's defaults. The tower reads them again each time it uses them.</summary>
    public sealed class TowerSettings
    {
        /// <summary>The master switch. Off hides the tower without stopping the stage loop.</summary>
        public bool TowerOn { get; set; } = true;

        /// <summary>1 to 3. A change applies from the next stage, since rivals stay fixed until the finish.</summary>
        public int RivalsPerSide { get; set; } = 2;

        /// <summary>What a club rally tower's rows are sorted by. A change applies at once.</summary>
        public TowerOrder TowerOrder { get; set; } = TowerOrder.RallyTime;

        /// <summary>The club to search alone, or null for all the Driver's clubs.</summary>
        public string? PinnedClubId { get; set; }

        /// <summary>Whether the tower follows Time Trial runs. A change applies from the next run.</summary>
        public bool TimeTrialOn { get; set; } = true;

        /// <summary>
        /// Which Time Trial board to compare against: the wet one when true, the dry one otherwise. Telemetry does
        /// not say which the Driver is on, so the Driver sets it.
        /// </summary>
        public bool TimeTrialWet { get; set; }

        /// <summary>The board a Time Trial run is compared against. A change applies from the next run.</summary>
        public TimeTrialBoard TimeTrialBoard { get; set; } = TimeTrialBoard.Friends;

        /// <summary>
        /// Whether RaceNet answers are being saved for test fixtures. While on, the Driver's own splits are fetched after
        /// each club stage too, so the saved data holds them.
        /// </summary>
        public bool SaveRaceNetData { get; set; }

        /// <summary>How long the final state stays after the finish, 0 to 120 seconds.</summary>
        public TimeSpan ResultHold { get; set; } = TimeSpan.FromSeconds(15);

        public OverlayAppearance Appearance { get; set; } = OverlayAppearance.Default;

        internal int ClampedRivalsPerSide => Math.Max(1, Math.Min(3, RivalsPerSide));

        internal TimeSpan ClampedResultHold =>
            ResultHold < TimeSpan.Zero ? TimeSpan.Zero : ResultHold > TimeSpan.FromSeconds(120) ? TimeSpan.FromSeconds(120) : ResultHold;
    }
}
