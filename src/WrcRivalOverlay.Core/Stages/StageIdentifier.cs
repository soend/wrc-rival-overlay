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
    /// One instance lives for a run of SimHub, since it remembers the stages finished and the club last matched.
    /// </summary>
    public sealed class StageIdentifier
    {
        private readonly RaceNetClient _client;
        private readonly HashSet<string> _finished = new HashSet<string>();
        private string? _previousClubId;

        public StageIdentifier(RaceNetClient client)
        {
            _client = client;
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
                var inPreviousClub = candidates.Where(c => c.ClubId == _previousClubId).ToList();
                if (inPreviousClub.Count != 1)
                    return StageIdentification.NoMatch(NoMatchReason.Ambiguous, lastError);
                match = inPreviousClub[0];
            }

            if (match == null)
                return lastFailure == RaceNetFailure.None
                    ? StageIdentification.NoMatch(NoMatchReason.NoOpenStageOnRoute)
                    : Failed(lastFailure, lastError);

            _previousClubId = match.ClubId;
            return StageIdentification.Matched(match, lastError);
        }

        private static StageIdentification Failed(RaceNetFailure failure, string? error) =>
            StageIdentification.NoMatch(failure == RaceNetFailure.SignIn ? NoMatchReason.SignInNeeded : NoMatchReason.RaceNetError, error);
    }
}
