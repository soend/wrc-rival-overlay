using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Rivals;
using WrcRivalOverlay.Core.Stages;
using WrcRivalOverlay.Core.Telemetry;
using WrcRivalOverlay.Core.Time;

namespace WrcRivalOverlay.Core.Tower
{
    /// <summary>
    /// A club rally stage: identifies the stage, places the Driver in the overall standings going in, picks the rivals
    /// and fetches their splits, then the standings after the stage for the position line. After the finish it checks
    /// the Driver's own result and fetches what the next stage will need.
    /// </summary>
    internal sealed class ClubRallyMode : RunMode
    {
        /// <summary>Shown on stream when the stage fits open rallies in more than one club.</summary>
        internal const string AmbiguousNotice = "More than one club fits this stage.\nPin your club in WRC rival tower.";

        /// <summary>While saving, how long to wait between asks for a board that does not list the Driver yet.</summary>
        internal static readonly TimeSpan OwnResultWait = TimeSpan.FromSeconds(30);

        /// <summary>While saving, how many more times the board is asked for after the first.</summary>
        internal const int OwnResultTries = 10;

        private readonly StageStarted _started;
        private readonly RaceNetClient _client;
        private readonly StageIdentifier _identifier;
        private readonly IClock _clock;
        private readonly Func<TowerSettings> _settings;
        private readonly Func<string> _accountName;
        private readonly LastFinish _lastFinish;
        private StageMatch? _match;
        private IReadOnlyList<StageMatch> _candidates = Array.Empty<StageMatch>();

        /// <param name="lastFinish">The Driver's result on the last stage the tower saw finished. Read and written under the lock.</param>
        public ClubRallyMode(StageRun run, StageStarted started, RaceNetClient client, StageIdentifier identifier, IClock clock,
            Func<TowerSettings> settings, Func<string> accountName, LastFinish lastFinish)
            : base(run)
        {
            _started = started;
            _client = client;
            _identifier = identifier;
            _clock = clock;
            _settings = settings;
            _accountName = accountName;
            _lastFinish = lastFinish;
        }

        public override OverlayMode Mode => OverlayMode.Club;

        public override async Task LoadAsync()
        {
            var run = Run;
            var identification = await _identifier.IdentifyAsync(_started.RouteId, _started.VehicleClassId, _settings().PinnedClubId, run.Token, run.RetryUntil)
                .ConfigureAwait(false);
            StageMatch match;
            lock (run.Lock)
            {
                if (!run.IsCurrent)
                    return;
                if (!identification.IsMatch)
                {
                    run.SetStatus(new TowerStatus(StatusFor(identification.Reason), error: identification.Error));
                    if (identification.Reason == NoMatchReason.Ambiguous)
                    {
                        _candidates = identification.Candidates;
                        run.ShowNotice(AmbiguousNotice);
                    }
                    return;
                }
                match = _match = identification.Match!;
                run.Label = match.Label;
                if (run.FinishMs != null)
                    _identifier.RecordFinished(match.Stage.LeaderboardId!);
                // A stage that ended before it was found still leaves its standings for between stages.
                if (run.Ended)
                    run.ShowStandingsAfter(new StandingsBoard(match.ClubId, match.Rally, run.FinishMs != null ? match.StageNumber : match.StageIndex));
                run.SetStatus(new TowerStatus(TowerStatusKind.Matched, match, error: identification.Error));
            }
            var leaderboardId = match.Stage.LeaderboardId!;

            Board? goingIn = null;
            if (match.PreviousStage != null)
            {
                goingIn = await BoardAsync(match, match.PreviousStage.LeaderboardId, cumulative: true).ConfigureAwait(false);
                if (goingIn == null)
                    return;
            }
            var results = await BoardAsync(match, leaderboardId, cumulative: false).ConfigureAwait(false);
            if (results == null)
                return;

            IReadOnlyList<Rival> rivals;
            lock (run.Lock)
            {
                if (!run.IsCurrent)
                    return;
                var field = Field.FirstStage();
                if (goingIn != null)
                {
                    goingIn = WithDriverListed(goingIn, match.PreviousStage!.LeaderboardId);
                    var driver = goingIn.Entries.FirstOrDefault(e => e.IsPlayerEntry);
                    run.DriverId = driver?.WrcPlayerId;
                    run.DriverName = driver?.DisplayName;
                    field = Field.AfterStage(goingIn, driver?.WrcPlayerId);
                }
                run.Field = field;
                run.DriverName ??= _lastFinish.Value?.DisplayName;

                var perSide = _settings().ClampedRivalsPerSide;
                rivals = goingIn == null
                    ? RivalSelection.PickOnFirstStage(results, run.DriverId, new HeldSplits(), perSide)
                    : RivalSelection.PickAfterPreviousStage(field, results, new HeldSplits(), perSide);
                if (rivals.Count == 0)
                {
                    run.SetStatus(new TowerStatus(TowerStatusKind.NoFinishersYet, match));
                    return;
                }
                run.SetStatus(new TowerStatus(TowerStatusKind.Matched, match, rivals.Select(r => r.DisplayName).ToList(), run.Status.Error));
                run.RivalsPicked(rivals, Held(leaderboardId, rivals));
            }

            foreach (var rival in rivals.Where(r => run.Held!.Get(r.WrcPlayerId) == null))
            {
                var splits = await _client.GetSplitsAsync(leaderboardId, rival.WrcPlayerId, run.Token, run.RetryUntil).ConfigureAwait(false);
                lock (run.Lock)
                {
                    if (!run.IsCurrent)
                        return;
                    if (!splits.IsSuccess)
                        run.SetStatus(Failed(splits.Failure, splits.Error, match, run.RivalNames));
                    else
                        run.SplitsArrived(rival.WrcPlayerId, splits.Value);
                }
            }

            // The overall standings after this stage, for the position line from the first split on.
            var standings = await BoardAsync(match, leaderboardId, cumulative: true).ConfigureAwait(false);
            lock (run.Lock)
            {
                if (!run.IsCurrent || standings == null)
                    return;
                run.Field = run.Field!.WithStageStandings(standings);
                run.Publish();
            }
        }

        public override void Finished()
        {
            if (_match != null)
            {
                _identifier.RecordFinished(_match.Stage.LeaderboardId!);
                Run.ShowStandingsAfter(new StandingsBoard(_match.ClubId, _match.Rally, _match.StageNumber));
            }
            RememberFinish();
        }

        /// <summary>
        /// Checks the Driver's own result on RaceNet while the tower still shows, then fetches the standings and rival
        /// splits for the next stage so they are held when it starts. While RaceNet data is being saved, it then fetches
        /// the Driver's own splits too.
        /// </summary>
        public override async Task AfterFinishAsync()
        {
            var run = Run;
            // The loading may still be under way. It needs to have found the stage and the rivals first.
            await Task.WhenAll(run.Work.Take(1)).ConfigureAwait(false);
            StageMatch? match;
            IReadOnlyList<StageMatch> candidates;
            lock (run.Lock)
                (match, candidates) = (_match, _candidates);
            if (match == null)
            {
                await LearnAsync(candidates).ConfigureAwait(false);
                return;
            }

            var results = await _client.GetBoardAsync(match.ClubId, match.Stage.LeaderboardId!, cumulative: false, run.Token, run.RetryUntil).ConfigureAwait(false);
            string? ownId;
            lock (run.Lock)
            {
                if (!run.IsCurrent)
                    return;
                var own = results.IsSuccess ? results.Value!.Entries.FirstOrDefault(e => e.IsPlayerEntry) : null;
                ownId = own?.WrcPlayerId;
                if (own != null)
                {
                    run.DriverId ??= own.WrcPlayerId;
                    run.DriverName ??= own.DisplayName;
                    run.RecordedFinish(own.TimeMs);
                    RememberFinish();
                    run.Publish();
                }
            }

            try
            {
                await PrefetchNextAsync(match).ConfigureAwait(false);
            }
            finally
            {
                // Started even when a newer run cut the prefetch short, and not stopped by one.
                if (_settings().SaveRaceNetData)
                    Run.TrackLasting(FetchOwnSplitsAsync(match, ownId));
            }
        }

        /// <summary>
        /// Fetches the Driver's own splits for the stage just finished, for the saved RaceNet data. RaceNet can take a
        /// while to list a result, so a board that does not list the Driver yet is asked again, up to
        /// <see cref="OwnResultTries"/> more times, <see cref="OwnResultWait"/> apart. A newer run does not stop it, since
        /// RaceNet can list the result only once the next stage has started.
        /// </summary>
        private async Task FetchOwnSplitsAsync(StageMatch match, string? ownId)
        {
            var run = Run;
            var leaderboardId = match.Stage.LeaderboardId!;
            try
            {
                for (var tries = 0; ownId == null && tries < OwnResultTries; tries++)
                {
                    await _clock.Delay(OwnResultWait, run.LastingToken).ConfigureAwait(false);
                    var board = await _client.GetBoardAsync(match.ClubId, leaderboardId, cumulative: false, run.LastingToken, run.RetryUntil).ConfigureAwait(false);
                    ownId = board.IsSuccess ? board.Value!.Entries.FirstOrDefault(e => e.IsPlayerEntry)?.WrcPlayerId : null;
                }
                if (ownId == null)
                    return;
                var splits = await _client.GetSplitsAsync(leaderboardId, ownId, run.LastingToken, run.RetryUntil).ConfigureAwait(false);
                if (splits.IsSuccess && run.GameSplitsMs != null)
                    run.Log(SplitLog.AgainstRaceNet(run.LogLabel, run.GameSplitsMs, splits.Value!));
            }
            catch (OperationCanceledException)
            {
            }
        }

        /// <summary>
        /// After an ambiguous stage, the one candidate whose board lists the Driver is the stage just driven. It settles
        /// the next tie. RaceNet is asked once per candidate. A board that does not list the Driver yet teaches nothing.
        /// </summary>
        private async Task LearnAsync(IReadOnlyList<StageMatch> candidates)
        {
            var run = Run;
            var listed = new List<StageMatch>();
            foreach (var candidate in candidates)
            {
                var board = await _client.GetBoardAsync(candidate.ClubId, candidate.Stage.LeaderboardId!, cumulative: false, run.Token, run.RetryUntil)
                    .ConfigureAwait(false);
                if (board.IsSuccess && (board.Value!.IsPlayerInLeaderboard || board.Value.Entries.Any(e => e.IsPlayerEntry)))
                    listed.Add(candidate);
            }
            if (listed.Count == 1 && !run.Token.IsCancellationRequested)
                _identifier.Learn(listed[0]);
        }

        public override TowerStatus Retired()
        {
            // The Driver has no result on this stage, so the board is the one going into it.
            if (_match != null)
                Run.ShowStandingsAfter(new StandingsBoard(_match.ClubId, _match.Rally, _match.StageIndex));
            return new TowerStatus(TowerStatusKind.Retired, _match, Run.RivalNames);
        }

        private async Task PrefetchNextAsync(StageMatch match)
        {
            var run = Run;
            var next = match.StageIndex + 1 < match.Rally.Stages.Count ? match.Rally.Stages[match.StageIndex + 1] : null;
            if (next?.LeaderboardId == null)
                return;

            var standings = await _client.GetBoardAsync(match.ClubId, match.Stage.LeaderboardId!, cumulative: true, run.Token, run.RetryUntil).ConfigureAwait(false);
            var results = await _client.GetBoardAsync(match.ClubId, next.LeaderboardId, cumulative: false, run.Token, run.RetryUntil).ConfigureAwait(false);
            if (!standings.IsSuccess || !results.IsSuccess)
                return;

            IReadOnlyList<Rival> rivals;
            lock (run.Lock)
            {
                if (!run.IsCurrent)
                    return;
                var goingIn = WithDriverListed(standings.Value!, match.Stage.LeaderboardId);
                rivals = RivalSelection.PickAfterPreviousStage(goingIn, results.Value!,
                    goingIn.Entries.FirstOrDefault(e => e.IsPlayerEntry)?.WrcPlayerId, new HeldSplits(), _settings().ClampedRivalsPerSide);
            }

            // The client keeps what it fetches, so the next stage's pick finds them held.
            foreach (var rival in rivals)
                await _client.GetSplitsAsync(next.LeaderboardId, rival.WrcPlayerId, run.Token, run.RetryUntil).ConfigureAwait(false);
        }

        /// <summary>The splits the client already holds for the rivals, so the comparison can start before any fetch.</summary>
        private HeldSplits Held(string leaderboardId, IEnumerable<Rival> rivals)
        {
            var held = new HeldSplits();
            foreach (var rival in rivals)
            {
                var known = _client.SplitsHeld(leaderboardId, rival.WrcPlayerId);
                if (known != null)
                    held.Add(rival.WrcPlayerId, known);
            }
            return held;
        }

        private async Task<Board?> BoardAsync(StageMatch match, string? leaderboardId, bool cumulative)
        {
            var run = Run;
            if (leaderboardId == null)
                return null;
            var board = await _client.GetBoardAsync(match.ClubId, leaderboardId, cumulative, run.Token, run.RetryUntil).ConfigureAwait(false);
            if (board.IsSuccess)
                return board.Value;
            lock (run.Lock)
            {
                if (run.IsCurrent)
                    run.SetStatus(Failed(board.Failure, board.Error, match, run.RivalNames));
            }
            return null;
        }

        /// <summary>
        /// RaceNet can take a while to list a result. When the standings lack the Driver but this tower saw the Driver
        /// finish that stage, the Driver is added to them at the rally total the tower worked out.
        /// </summary>
        private Board WithDriverListed(Board standings, string? leaderboardId) =>
            WithDriverListed(standings, leaderboardId, _lastFinish.Value, _accountName());

        /// <summary>
        /// <paramref name="standings"/> after <paramref name="leaderboardId"/>, with the Driver added from
        /// <paramref name="finished"/> when they lack the Driver and that is a finish of the same stage.
        /// </summary>
        internal static Board WithDriverListed(Board standings, string? leaderboardId, FinishedStage? finished, string accountName)
        {
            if (standings.Entries.Any(e => e.IsPlayerEntry) || finished == null || finished.LeaderboardId != leaderboardId)
                return standings;
            var driver = new BoardEntry(finished.DisplayName ?? accountName, finished.DriverId ?? "", leaderboardId, 0,
                finished.StageTimeMs, finished.TotalMs, 0, isPlayerEntry: true);
            // A tie goes the Driver's way, as everywhere in the field.
            var entries = standings.Entries.Where(e => e.TimeAccumulatedMs < finished.TotalMs)
                .Concat(new[] { driver })
                .Concat(standings.Entries.Where(e => e.TimeAccumulatedMs >= finished.TotalMs))
                .ToList();
            return new Board(entries, true);
        }

        private void RememberFinish()
        {
            var run = Run;
            if (_match == null || run.FinishMs == null)
                return;
            _lastFinish.Value = new FinishedStage(_match.Stage.LeaderboardId!, run.DriverId, run.DriverName,
                run.FinishMs.Value, (run.Field?.DriverGoingInMs ?? 0) + run.FinishMs.Value);
        }

        private static TowerStatus Failed(RaceNetFailure failure, string? error, StageMatch match, IReadOnlyList<string> rivals) =>
            new TowerStatus(failure == RaceNetFailure.SignIn ? TowerStatusKind.SignInNeeded : TowerStatusKind.RaceNetError, match, rivals, error);

        private static TowerStatusKind StatusFor(NoMatchReason reason)
        {
            switch (reason)
            {
                case NoMatchReason.SignInNeeded: return TowerStatusKind.SignInNeeded;
                case NoMatchReason.Ambiguous: return TowerStatusKind.Ambiguous;
                case NoMatchReason.RaceNetError: return TowerStatusKind.RaceNetError;
                default: return TowerStatusKind.NoOpenStageOnRoute;
            }
        }

        /// <summary>The Driver's result on the last club rally stage the tower saw finished, kept across runs.</summary>
        internal sealed class LastFinish
        {
            public FinishedStage? Value { get; set; }
        }

        internal sealed class FinishedStage
        {
            public FinishedStage(string leaderboardId, string? driverId, string? displayName, long stageTimeMs, long totalMs)
            {
                LeaderboardId = leaderboardId;
                DriverId = driverId;
                DisplayName = displayName;
                StageTimeMs = stageTimeMs;
                TotalMs = totalMs;
            }

            public string LeaderboardId { get; }

            public string? DriverId { get; }

            public string? DisplayName { get; }

            public long StageTimeMs { get; }

            public long TotalMs { get; }
        }
    }
}
