using System;
using System.Collections.Generic;
using WrcRivalOverlay.Core.RaceNet;

namespace WrcRivalOverlay.Core.Stages
{
    /// <summary>Why no stage was matched. Each maps to a status line message.</summary>
    public enum NoMatchReason
    {
        /// <summary>A stage was matched.</summary>
        None,

        SignInNeeded,

        /// <summary>No open rally in the clubs searched has a stage on this route and car class that the Driver has not driven.</summary>
        NoOpenStageOnRoute,

        /// <summary>Several stages fit and neither the previous club nor a pinned club settles it. A club should be pinned.</summary>
        Ambiguous,

        /// <summary>RaceNet failed and nothing matched. <see cref="StageIdentification.Error"/> says how.</summary>
        RaceNetError,
    }

    /// <summary>The outcome of identifying the stage: a match, or the reason there is none.</summary>
    public sealed class StageIdentification
    {
        private StageIdentification(StageMatch? match, NoMatchReason reason, string? error, IReadOnlyList<StageMatch>? candidates = null)
        {
            Match = match;
            Reason = reason;
            Error = error;
            Candidates = candidates ?? Array.Empty<StageMatch>();
        }

        public bool IsMatch => Match != null;

        public StageMatch? Match { get; }

        public NoMatchReason Reason { get; }

        /// <summary>The last RaceNet error met on the way, for the status line. Can be set alongside a match.</summary>
        public string? Error { get; }

        /// <summary>When ambiguous, the stages that still fit, so the club can be learned from the Driver's result after the finish.</summary>
        public IReadOnlyList<StageMatch> Candidates { get; }

        internal static StageIdentification Matched(StageMatch match, string? error) => new StageIdentification(match, NoMatchReason.None, error);

        internal static StageIdentification NoMatch(NoMatchReason reason, string? error = null) => new StageIdentification(null, reason, error);

        internal static StageIdentification Ambiguous(IReadOnlyList<StageMatch> candidates, string? error) =>
            new StageIdentification(null, NoMatchReason.Ambiguous, error, candidates);
    }

    /// <summary>The club and rally last matched. The plugin saves it, so a tie can be settled after SimHub restarts.</summary>
    public sealed class PreviousRally
    {
        public PreviousRally(string clubId, string rallyId)
        {
            ClubId = clubId;
            RallyId = rallyId;
        }

        public string ClubId { get; }

        public string RallyId { get; }

        internal bool Is(StageMatch match) => match.ClubId == ClubId && match.Rally.RallyId == RallyId;
    }

    /// <summary>The club rally stage the Driver is on.</summary>
    public sealed class StageMatch
    {
        public StageMatch(string clubId, string clubName, ClubRally rally, int stageIndex)
        {
            ClubId = clubId;
            ClubName = clubName;
            Rally = rally;
            StageIndex = stageIndex;
        }

        public string ClubId { get; }

        public string ClubName { get; }

        public ClubRally Rally { get; }

        /// <summary>The stage's place in <see cref="ClubRally.Stages"/>, from 0.</summary>
        public int StageIndex { get; }

        /// <summary>The stage number as shown, from 1.</summary>
        public int StageNumber => StageIndex + 1;

        public RallyStage Stage => Rally.Stages[StageIndex];

        /// <summary>The stage before this one, whose overall standings are the standings going in. Null on the first stage.</summary>
        public RallyStage? PreviousStage => StageIndex == 0 ? null : Rally.Stages[StageIndex - 1];

        public bool IsFirstStage => StageIndex == 0;

        /// <summary>The header label, such as "SS2 Ljosdalstjønn".</summary>
        public string Label => $"SS{StageNumber} {Stage.RouteName}".TrimEnd();
    }
}
