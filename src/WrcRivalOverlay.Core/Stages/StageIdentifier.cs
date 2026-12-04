using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.RaceNet;

namespace WrcRivalOverlay.Core.Stages
{
    /// <summary>
    /// Finds the club rally stage the Driver has just started, by the spec's rules in "Identifying the stage".
    /// One instance lives for a run of SimHub, since it remembers the stages finished and the club last matched. The
    /// rally last matched outlives it: the plugin saves it through <see cref="PreviousRallyChanged"/> and passes it back in.
    /// </summary>
    public sealed class StageIdentifier
    {
        private readonly RaceNetClient _client;
        private readonly HashSet<string> _finished = new HashSet<string>();
        private string? _previousClubId;
        private PreviousRally? _previousRally;

        /// <param name="previousRally">The rally matched last, as saved from an earlier run of SimHub, or null.</param>
        public StageIdentifier(RaceNetClient client, PreviousRally? previousRally = null)
        {
            _client = client;
            _previousRally = previousRally;
        }

        /// <summary>
        /// Raised when a different rally is matched or learned, for the plugin to save. Raised on the thread that
        /// identifies, so handlers must return quickly.
        /// </summary>
        public event Action<PreviousRally>? PreviousRallyChanged;

        /// <summary>The rally matched or learned last, or null before the first.</summary>
        public PreviousRally? PreviousRally => _previousRally;

        /// <summary>
        /// Takes the stage an ambiguous identification turned out to be, once RaceNet lists the Driver's result on it:
        /// the stage counts as driven, and its club and rally settle the next tie.
        /// </summary>
        public void Learn(StageMatch match)
        {
            RecordFinished(match.Stage.LeaderboardId!);
            Remember(match);
        }

        /// <summary>Records that the Driver finished the stage with this leaderboard id in this run of SimHub.</summary>
        public void RecordFinished(string leaderboardId) => _finished.Add(leaderboardId);

        /// <summary>
        /// Call when a stage starts in clubs mode and is not a shakedown. A club that fails to load, or a board that
        /// fails, adds no candidate but does not stop the search. The last such error is kept on the result.
        /// </summary>
        /// <param name="routeId">Telemetry's <c>route_id</c>.</param>
        /// <param name="vehicleClassId">Telemetry's <c>vehicle_class_id</c>.</param>
        /// <param name="pinnedClubId">The club pinned in settings, or null.</param>
        /// <param name="retryUntil">Passed to each RaceNet call, see <see cref="RaceNetClient"/>.</param>
        [SuppressMessage("Design", "CA1068:CancellationToken parameters must come last",
            Justification = "Takes the same two tokens, in the same order, as the RaceNetClient calls it makes.")]
        public async Task<StageIdentification> IdentifyAsync(int routeId, int vehicleClassId, string? pinnedClubId,
            CancellationToken cancellationToken = default, CancellationToken? retryUntil = null)
        {
            var clubs = await _client.GetClubsAsync(cancellationToken, retryUntil).ConfigureAwait(false);
            if (!clubs.IsSuccess)
                return Failed(clubs.Failure, clubs.Error);

            // Rule 1.
            var searched = clubs.Value!.Where(c => c.IsActiveNow && (pinnedClubId == null || c.ClubId == pinnedClubId));

            var candidates = new List<StageMatch>();
            RaceNetFailure lastFailure = RaceNetFailure.None;
            string? lastError = null;
            foreach (var membership in searched)
            {
                var club = await _client.GetClubAsync(membership.ClubId, cancellationToken, retryUntil).ConfigureAwait(false);
                if (!club.IsSuccess)
                {
                    (lastFailure, lastError) = (club.Failure, club.Error);
                    continue;
                }

                // Rule 2, and rule 3's car class. A rally that fixes no class takes any car.
                var rallies = club.Value!.Rallies.Where(r =>
                    r.Status == RallyStatus.Open && (r.VehicleClassId == null || r.VehicleClassId == vehicleClassId));
                foreach (var rally in rallies)
                {
                    // Rule 3: the first stage in order on this route without a result for the Driver.
                    for (var i = 0; i < rally.Stages.Count; i++)
                    {
                        var stage = rally.Stages[i];
                        if (stage.RouteId != routeId || stage.LeaderboardId == null)
                            continue;
                        if (_finished.Contains(stage.LeaderboardId))
                            continue; // Rule 4.

                        var board = await _client.GetBoardAsync(membership.ClubId, stage.LeaderboardId, cumulative: false, cancellationToken, retryUntil)
                            .ConfigureAwait(false);
                        if (!board.IsSuccess)
                        {
                            // Whether the Driver drove this stage is unknown, so the rally offers no candidate.
                            (lastFailure, lastError) = (board.Failure, board.Error);
                            break;
                        }
                        if (board.Value!.IsPlayerInLeaderboard || board.Value.Entries.Any(e => e.IsPlayerEntry))
                            continue;
                        candidates.Add(new StageMatch(membership.ClubId, membership.ClubName, rally, i));
                        break;
                    }
                }
            }

            // Rule 5. The pinned club needs no tie-break of its own here: when one is pinned, rule 1 searched only it.
            var match = candidates.Count == 1 ? candidates[0] : null;
            if (candidates.Count > 1)
            {
                var reachable = await ReachableAsync(candidates, cancellationToken, retryUntil).ConfigureAwait(false);
                // RaceNet can be slow to list a result. Dropping every candidate would hide a real stage, so keep the tie.
                if (reachable.Count > 0)
                    candidates = reachable;
                match = candidates.Count == 1 ? candidates[0]
                    : One(candidates.Where(c => _previousRally != null && _previousRally.Is(c)))
                      ?? One(candidates.Where(c => c.ClubId == _previousClubId));
                if (match == null)
                    return StageIdentification.Ambiguous(candidates, lastError);
            }

            if (match == null)
                return lastFailure == RaceNetFailure.None
                    ? StageIdentification.NoMatch(NoMatchReason.NoOpenStageOnRoute)
                    : Failed(lastFailure, lastError);

            Remember(match);
            return StageIdentification.Matched(match, lastError);
        }

        /// <summary>
        /// The Driver drives a club rally's stages in order, so a candidate is only reachable once the stage before it is
        /// driven. A board that fails to load leaves the candidate in, since whether it is reachable is unknown.
        /// </summary>
        [SuppressMessage("Design", "CA1068:CancellationToken parameters must come last",
            Justification = "Takes the same two tokens, in the same order, as the RaceNetClient calls it makes.")]
        private async Task<List<StageMatch>> ReachableAsync(List<StageMatch> candidates, CancellationToken cancellationToken, CancellationToken? retryUntil)
        {
            var reachable = new List<StageMatch>();
            foreach (var candidate in candidates)
            {
                var previous = candidate.PreviousStage?.LeaderboardId;
                if (previous == null || _finished.Contains(previous))
                {
                    reachable.Add(candidate);
                    continue;
                }
                var board = await _client.GetBoardAsync(candidate.ClubId, previous, cumulative: false, cancellationToken, retryUntil).ConfigureAwait(false);
                if (!board.IsSuccess || board.Value!.IsPlayerInLeaderboard || board.Value.Entries.Any(e => e.IsPlayerEntry))
                    reachable.Add(candidate);
            }
            return reachable;
        }

        private static StageMatch? One(IEnumerable<StageMatch> matches)
        {
            var list = matches.Take(2).ToList();
            return list.Count == 1 ? list[0] : null;
        }

        private void Remember(StageMatch match)
        {
            _previousClubId = match.ClubId;
            if (_previousRally != null && _previousRally.Is(match))
                return;
            _previousRally = new PreviousRally(match.ClubId, match.Rally.RallyId);
            PreviousRallyChanged?.Invoke(_previousRally);
        }

        private static StageIdentification Failed(RaceNetFailure failure, string? error) =>
            StageIdentification.NoMatch(failure == RaceNetFailure.SignIn ? NoMatchReason.SignInNeeded : NoMatchReason.RaceNetError, error);
    }
}
