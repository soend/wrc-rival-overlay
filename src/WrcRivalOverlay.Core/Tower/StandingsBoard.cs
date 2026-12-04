using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Stages;

namespace WrcRivalOverlay.Core.Tower
{
    /// <summary>
    /// The board shown between club rally stages: the overall standings after the last stage the Driver finished, or
    /// the first stage's times while the Driver has none. It belongs to one rally and is fetched again every
    /// <see cref="RefreshEvery"/> while it can show, since other drivers keep finishing. Read and changed under the
    /// tower's lock.
    /// </summary>
    internal sealed class StandingsBoard
    {
        public static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(60);

        /// <summary>A rally the tower followed a stage of, with <paramref name="stagesDone"/> stages behind the Driver.</summary>
        public StandingsBoard(string clubId, ClubRally rally, int stagesDone)
        {
            ClubId = clubId;
            Rally = rally;
            StagesDone = stagesDone;
        }

        private StandingsBoard(string pinnedClubId)
        {
            ClubId = pinnedClubId;
            PinnedClubId = pinnedClubId;
        }

        /// <summary>The pinned club's open rally, found on the first fetch along with how far the Driver has got in it.</summary>
        public static StandingsBoard ForPinnedClub(string clubId) => new StandingsBoard(clubId);

        public string ClubId { get; }

        /// <summary>Set when the board came from the pinned club rather than a stage the tower followed.</summary>
        public string? PinnedClubId { get; }

        /// <summary>Null until a pinned club's rally is found.</summary>
        public ClubRally? Rally { get; private set; }

        /// <summary>The stages the Driver has finished, counting from the start. Zero shows the first stage's times.</summary>
        public int StagesDone { get; private set; }

        public Board? Board { get; private set; }

        public bool Fetching { get; set; }

        public DateTimeOffset? FetchedAt { get; set; }

        public bool IsDue(DateTimeOffset now) => !Fetching && (FetchedAt == null || now - FetchedAt.Value >= RefreshEvery);

        public void Take(Fetched fetched)
        {
            Rally = fetched.Rally;
            StagesDone = fetched.StagesDone;
            Board = fetched.Board;
        }

        /// <summary>
        /// Fetches the board, finding the pinned club's rally first when it is not known. Null when RaceNet fails, or the
        /// pinned club has no open rally to show, or more than one and none was matched last.
        /// </summary>
        [SuppressMessage("Design", "CA1068:CancellationToken parameters must come last", Justification = "Matches the other fetches.")]
        public async Task<Fetched?> FetchAsync(RaceNetClient client, PreviousRally? previous, CancellationToken token)
        {
            var rally = Rally;
            var done = StagesDone;
            if (rally == null)
            {
                var club = await client.GetClubAsync(ClubId, token).ConfigureAwait(false);
                if (!club.IsSuccess)
                    return null;
                var open = club.Value!.Rallies.Where(r => r.Status == RallyStatus.Open).ToList();
                rally = open.FirstOrDefault(r => previous != null && previous.ClubId == ClubId && previous.RallyId == r.RallyId)
                    ?? (open.Count == 1 ? open[0] : null);
                if (rally == null)
                    return null;

                // The Driver drives a rally's stages in order, so the stages done are those up to the first without the Driver.
                done = 0;
                foreach (var stage in rally.Stages)
                {
                    if (stage.LeaderboardId == null)
                        break;
                    var results = await client.GetBoardAsync(ClubId, stage.LeaderboardId, cumulative: false, token).ConfigureAwait(false);
                    if (!results.IsSuccess)
                        return null;
                    if (!results.Value!.IsPlayerInLeaderboard && !results.Value.Entries.Any(e => e.IsPlayerEntry))
                        break;
                    done++;
                }
            }

            if (rally.Stages.Count == 0)
                return null;
            var shown = rally.Stages[Math.Max(0, done - 1)];
            if (shown.LeaderboardId == null)
                return null;
            var board = await client.GetBoardAsync(ClubId, shown.LeaderboardId, cumulative: done > 0, token).ConfigureAwait(false);
            return board.IsSuccess ? new Fetched(rally, done, board.Value!) : null;
        }

        /// <summary>
        /// The state to draw, or null while there is nothing to list. The top <paramref name="rows"/> drivers, then the
        /// Driver's own row when the Driver is lower. A Driver the standings do not list yet is added from
        /// <paramref name="lastFinish"/> when that is a finish of the stage they are after.
        /// </summary>
        public OverlayState? State(int rows, ClubRallyMode.FinishedStage? lastFinish, string accountName, OverlayAppearance appearance,
            int splitSeq)
        {
            if (Rally == null || Board == null)
                return null;
            var ofStage = StagesDone == 0;
            var board = ofStage ? Board : ClubRallyMode.WithDriverListed(Board, Rally.Stages[StagesDone - 1].LeaderboardId, lastFinish, accountName);

            // Penalty-only entries have no player and are left off, as everywhere else.
            var entries = board.Entries.Where(e => e.WrcPlayerId != null || e.IsPlayerEntry).ToList();
            if (entries.Count == 0)
                return null;
            long TimeOf(BoardEntry e) => ofStage ? e.TimeMs : e.TimeAccumulatedMs;
            var leader = TimeOf(entries[0]);
            var all = entries.Select((e, i) =>
                new OverlayStandingsRow(i + 1, e.DisplayName, e.IsPlayerEntry, TimeOf(e), i == 0 ? (long?)null : TimeOf(e) - leader)).ToList();
            var shown = all.Take(rows).ToList();
            var driver = all.Skip(rows).FirstOrDefault(r => r.IsDriver);
            if (driver != null)
                shown.Add(driver);

            var label = ofStage ? $"SS1 {Rally.Stages[0].RouteName}".TrimEnd() : string.IsNullOrWhiteSpace(Rally.Location) ? "Rally standings" : Rally.Location;
            return OverlayState.ShowStandings(OverlaySource.Live, new OverlayStage(label, Rally.Stages.Count, StagesDone),
                new OverlayStandings(ofStage ? OverlayStandingsOf.Stage : OverlayStandingsOf.Rally, shown), appearance, splitSeq);
        }

        internal sealed class Fetched
        {
            public Fetched(ClubRally rally, int stagesDone, Board board)
            {
                Rally = rally;
                StagesDone = stagesDone;
                Board = board;
            }

            public ClubRally Rally { get; }

            public int StagesDone { get; }

            public Board Board { get; }
        }
    }
}
