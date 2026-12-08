using System;
using System.Collections.Generic;
using WrcRivalOverlay.Core.Stages;

namespace WrcRivalOverlay.Core.Tower
{
    /// <summary>What the status line on the settings screen states. It also says why the tower is hidden.</summary>
    public enum TowerStatusKind
    {
        /// <summary>No run yet, a game mode the tower does not follow, a shakedown, or a run joined part way.</summary>
        NotInClubStage,

        /// <summary>The stage is known. <see cref="TowerStatus.Rivals"/> holds the rivals once they are picked.</summary>
        Matched,

        SignInNeeded,

        /// <summary>No open rally in the clubs searched uses this route and car class on a stage not yet driven.</summary>
        NoOpenStageOnRoute,

        /// <summary>Several stages fit. A club should be pinned.</summary>
        Ambiguous,

        /// <summary>No driver with splits has finished this stage yet, so there is no rival.</summary>
        NoFinishersYet,

        /// <summary>A Time Trial run on a stage, car class and surface where no friend has a time with splits.</summary>
        NoFriendTimes,

        /// <summary>A Time Trial run against every player on a stage, car class and surface where nobody has a time with splits.</summary>
        NoTimeTrialTimes,

        /// <summary>RaceNet failed. <see cref="TowerStatus.Error"/> says how.</summary>
        RaceNetError,

        /// <summary>The Driver's run ended in terminal damage, a retirement or a disqualification.</summary>
        Retired,
    }

    public sealed class TowerStatus
    {
        public TowerStatus(TowerStatusKind kind, StageMatch? match = null, IReadOnlyList<string>? rivals = null, string? error = null,
            TimeTrialRoute? timeTrial = null)
        {
            TimeTrial = timeTrial;
            Kind = kind;
            Match = match;
            Rivals = rivals ?? Array.Empty<string>();
            Error = error;
        }

        public TowerStatusKind Kind { get; }

        /// <summary>The club, rally and stage, when known.</summary>
        public StageMatch? Match { get; }

        /// <summary>In a Time Trial, the route, surface and board. Null in a club rally.</summary>
        public TimeTrialRoute? TimeTrial { get; }

        /// <summary>The rivals' display names in pick order.</summary>
        public IReadOnlyList<string> Rivals { get; }

        /// <summary>The last RaceNet error, for the status line. It can come with a match.</summary>
        public string? Error { get; }

        internal bool SameAs(TowerStatus other) =>
            Kind == other.Kind && ReferenceEquals(Match, other.Match) && (TimeTrial == null ? other.TimeTrial == null : TimeTrial.SameAs(other.TimeTrial)) && Error == other.Error && string.Join("\n", Rivals) == string.Join("\n", other.Rivals);
    }
}
