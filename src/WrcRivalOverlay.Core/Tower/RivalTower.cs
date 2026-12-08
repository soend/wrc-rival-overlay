using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Stages;
using WrcRivalOverlay.Core.Telemetry;
using WrcRivalOverlay.Core.Time;

namespace WrcRivalOverlay.Core.Tower
{
    /// <summary>
    /// The per-stage loop, for club rally stages and for Time Trial runs against friends or every player. It takes telemetry samples,
    /// works out the stage and its rivals from RaceNet, follows the
    /// Driver's splits and publishes the overlay state whenever it changes. The plugin and the replay host each make
    /// one for a run and call <see cref="Push"/> with every sample.
    /// <para>
    /// What differs between the two lives in <see cref="ClubRallyMode"/> and <see cref="TimeTrialMode"/>, one made for
    /// each run. The tower keeps the lock, the stage events, the comparison and the state it publishes.
    /// </para>
    /// <para>
    /// RaceNet calls run in the background. Their results and the samples are applied under one lock, and
    /// <see cref="StateChanged"/>, <see cref="StatusChanged"/> and <see cref="RunStarted"/> are raised under it, in order, so handlers must
    /// return quickly and must not call back into the tower.
    /// </para>
    /// </summary>
    public sealed class RivalTower : IDisposable
    {
        private readonly RaceNetClient _client;
        private readonly StageIdentifier _identifier;
        private readonly IClock _clock;
        private readonly Func<TowerSettings> _settings;
        private readonly Func<string> _accountName;
        private readonly Action<string> _log;
        private int _splitsLogged;
        private readonly object _lock = new object();

        // Work that outlives its run, cancelled only when the tower is thrown away. Not disposed: it has no timer or
        // linked tokens, and that work can still be reading its token.
        [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "See above.")]
        private readonly CancellationTokenSource _disposed = new CancellationTokenSource();
        private readonly List<Task> _lasting = new List<Task>();
        private readonly StageEventDeriver _deriver = new StageEventDeriver();

        // Kept across runs for the modes: route names seen this run of SimHub, and the Driver's last club rally finish.
        private readonly Dictionary<int, string> _routeNames = new Dictionary<int, string>();
        private readonly ClubRallyMode.LastFinish _lastFinish = new ClubRallyMode.LastFinish();

        private StageRun? _run;
        private RunMode? _mode;

        // The start of the current run and the club pinned then, to search again when a club is pinned mid-stage.
        private StageStarted? _started;
        private string? _pinnedAtStart;
        private int _splitSeq;
        private string? _lastJson;

        // The board shown between club rally stages, from the last club stage that ended or else the pinned club.
        private StandingsBoard? _standings;

        /// <param name="settings">Read again on every use, so changes apply at once.</param>
        /// <param name="accountName">
        /// The signed-in account's display name, for the Driver's row until a board lists the Driver. On a rally's
        /// first stage no board does.
        /// </param>
        public RivalTower(RaceNetClient client, StageIdentifier identifier, IClock clock, Func<TowerSettings> settings, string accountName)
            : this(client, identifier, clock, settings, () => accountName, null)
        {
        }

        /// <param name="accountName">
        /// Read again on every use, so the plugin can create the tower before the Driver signs in and fill the name in
        /// once RaceNet gives it.
        /// </param>
        /// <param name="log">
        /// Gets a line for each split time the game sends in a run the tower follows, a check of them at the finish, and
        /// while RaceNet data is saved, how they compare with RaceNet's. Called under the tower's lock or from its RaceNet
        /// work, so it must return quickly.
        /// </param>
        public RivalTower(RaceNetClient client, StageIdentifier identifier, IClock clock, Func<TowerSettings> settings, Func<string> accountName,
            Action<string>? log = null)
        {
            _log = log ?? (_ => { });
            _client = client;
            _identifier = identifier;
            _clock = clock;
            _settings = settings;
            _accountName = accountName;
            State = OverlayState.Hidden(OverlaySource.Live);
            Status = new TowerStatus(TowerStatusKind.NotInClubStage);
        }

        /// <summary>Raised with the whole state whenever anything in it changes.</summary>
        public event Action<OverlayState>? StateChanged;

        /// <summary>Raised whenever the status line changes.</summary>
        public event Action<TowerStatus>? StatusChanged;

        /// <summary>
        /// Raised when the tower starts following a run: a club rally stage, or a Time Trial run with Time Trial on.
        /// Not for a shakedown or a game mode it does not follow.
        /// </summary>
        public event Action? RunStarted;

        public OverlayState State { get; private set; }

        public TowerStatus Status { get; private set; }

        /// <summary>The background RaceNet work for the current stage and the prefetch after it. Tests and the replay host can wait on it.</summary>
        public Task Pending
        {
            get
            {
                lock (_lock)
                    return Task.WhenAll((_run?.Work ?? Enumerable.Empty<Task>()).Concat(_lasting).ToList());
            }
        }

        /// <summary>Takes the next telemetry sample.</summary>
        public void Push(TelemetrySample sample)
        {
            lock (_lock)
            {
                var events = _deriver.Push(sample);
                foreach (var e in events)
                    Handle(e);
                LogSplitsSent();
                FetchStandingsIfDue();
                // Between events only the end of the result hold can change the state.
                if (events.Count > 0 || _run?.HoldUntil != null && State.Phase != OverlayPhase.Hidden)
                    Publish();
            }
        }

        /// <summary>
        /// Re-reads the settings and the clock without a sample: call it when a setting changes and now and then when
        /// samples stop, so the result hold ends on time.
        /// </summary>
        public void Refresh()
        {
            lock (_lock)
            {
                // A change of pinned club during a club rally stage applies at once: the stage is searched again, and the
                // tower fills in for the splits already passed.
                if (_run != null && !_run.Ended && _mode is ClubRallyMode && _started != null && _settings().PinnedClubId != _pinnedAtStart)
                {
                    _deriver.ForgetSplitsTotal();
                    StartRun(_started);
                }
                FetchStandingsIfDue();
                Publish();
            }
        }

        private void Handle(StageEvent e)
        {
            switch (e)
            {
                case StageStarted started:
                    StartRun(started);
                    break;
                case SplitCrossed split:
                    if (_run?.Comparison != null && _run.FinishMs == null)
                    {
                        _run.Comparison.SplitCrossed(split.DurationMs);
                        _splitSeq++;
                    }
                    break;
                case StageFinished finished:
                    if (_run != null && !_run.Ended)
                    {
                        LogSplitsSent();
                        _run.GameSplitsMs = finished.GameSplitsMs;
                        foreach (var line in SplitLog.AtFinish(_run.LogLabel, finished.StageTimeMs, finished.GameSplitsMs, _run.SplitsTotal))
                            _log(line);
                        Finish(_run, finished.StageTimeMs);
                    }
                    break;
                case StageRetired _:
                    if (_run != null && !_run.Ended)
                    {
                        _run.Retired = true;
                        _run.StopRetrying();
                        SetStatus(_mode!.Retired());
                    }
                    break;
            }
        }

        private void StartRun(StageStarted started)
        {
            _run?.Cancel();
            _run = null;
            _mode = null;
            _started = started;
            _splitsLogged = 0;
            _pinnedAtStart = _settings().PinnedClubId;
            var timeTrial = started.IsTimeTrial && _settings().TimeTrialOn;
            if (started.JoinedPartWay || !started.IsClubStage && !timeTrial)
            {
                SetStatus(new TowerStatus(TowerStatusKind.NotInClubStage));
                return;
            }

            // The board belongs to a club rally, so a Time Trial run puts it away.
            if (timeTrial)
                _standings = null;

            var run = _run = new StageRun(this);
            var mode = _mode = timeTrial
                ? (RunMode)new TimeTrialMode(run, started, _client, _settings, _routeNames)
                : new ClubRallyMode(run, started, _client, _identifier, _clock, _settings, _accountName, _lastFinish);
            RunStarted?.Invoke();
            run.Track(mode.LoadAsync());
        }

        /// <summary>Cancels the current run's RaceNet work. Call it when the tower is thrown away.</summary>
        public void Dispose()
        {
            lock (_lock)
            {
                _run?.Cancel();
                _disposed.Cancel();
            }
        }

        internal object Lock => _lock;

        internal void Log(string line) => _log(line);

        /// <summary>Cancelled only when the tower is thrown away.</summary>
        internal CancellationToken DisposedToken => _disposed.Token;

        /// <summary>Keeps work that a newer run does not stop, for <see cref="Pending"/>, and swallows its cancellation.</summary>
        internal void TrackLasting(Task task)
        {
            lock (_lock)
            {
                _lasting.RemoveAll(t => t.IsCompleted);
                _lasting.Add(task.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default));
            }
        }

        /// <summary>Logs the split times the game has sent since the last call, in a run the tower follows.</summary>
        private void LogSplitsSent()
        {
            var sent = _deriver.GameSplitsMs;
            if (_run == null || _run.Ended)
            {
                _splitsLogged = sent.Count;
                return;
            }
            for (; _splitsLogged < sent.Count; _splitsLogged++)
                _log(SplitLog.SplitSent(_run.LogLabel, _splitsLogged + 1, sent[_splitsLogged]));
        }


        internal bool IsCurrent(StageRun run) => ReferenceEquals(run, _run);

        /// <summary>Makes <paramref name="board"/> the one shown between stages. It is fetched once the run has ended.</summary>
        internal void ShowStandingsAfter(StandingsBoard board) => _standings = board;

        /// <summary>
        /// While the standings board is on and no run the tower follows is under way, fetches the board when it is new
        /// or <see cref="StandingsBoard.RefreshEvery"/> old. With no board from a stage, the pinned club gives one.
        /// </summary>
        private void FetchStandingsIfDue()
        {
            var settings = _settings();
            if (!settings.StandingsOn || _run != null && !_run.Ended)
                return;
            if (_standings == null || _standings.PinnedClubId != null && _standings.PinnedClubId != settings.PinnedClubId)
                _standings = settings.PinnedClubId == null ? null : StandingsBoard.ForPinnedClub(settings.PinnedClubId);
            var board = _standings;
            if (board == null || !board.IsDue(_clock.UtcNow))
                return;
            board.Fetching = true;
            TrackLasting(FetchStandingsAsync(board));
        }

        private async Task FetchStandingsAsync(StandingsBoard board)
        {
            StandingsBoard.Fetched? fetched = null;
            try
            {
                fetched = await board.FetchAsync(_client, _identifier.PreviousRally, _disposed.Token).ConfigureAwait(false);
            }
            finally
            {
                lock (_lock)
                {
                    // A failure waits as long as a refresh before the next try.
                    board.Fetching = false;
                    board.FetchedAt = _clock.UtcNow;
                    if (fetched != null)
                        board.Take(fetched);
                    if (ReferenceEquals(board, _standings))
                        Publish();
                }
            }
        }

        /// <summary>True while the run's result still shows after the finish.</summary>
        internal bool IsHolding(StageRun run) => run.HoldUntil != null && _clock.UtcNow < run.HoldUntil;

        /// <summary>Starts the comparison once the first rival splits are held, then catches up with the splits already passed.</summary>
        internal void StartComparison(StageRun run)
        {
            var counts = run.Rivals!.Select(r => run.Held!.Get(r.WrcPlayerId)).Where(s => s != null).Select(s => s!.Count).ToList();
            // N is the split count most of the held rivals have. Ties go to the earlier rival in pick order.
            var splitsTotal = counts.GroupBy(c => c).OrderByDescending(g => g.Count()).First().Key;
            run.SplitsTotal = splitsTotal;
            run.Comparison = new StageComparison(run.Rivals!, run.Held!, splitsTotal, run.Field!.DriverGoingInMs);
            foreach (var e in _deriver.SetSplitsTotal(splitsTotal))
                Handle(e);
            if (run.FinishMs != null)
                run.Comparison.Finished(run.FinishMs.Value);
        }

        private void Finish(StageRun run, long stageTimeMs)
        {
            run.FinishMs = stageTimeMs;
            run.HoldUntil = _clock.UtcNow + _settings().ClampedResultHold;
            run.StopRetrying();
            _mode!.Finished();
            if (run.Comparison != null)
            {
                run.Comparison.Finished(stageTimeMs);
                _splitSeq++;
            }
            Publish();
            run.Track(_mode.AfterFinishAsync());
        }

        /// <summary>Works out the state from what is held now and raises <see cref="StateChanged"/> if it differs from the last one.</summary>
        internal void Publish()
        {
            var state = Current(_settings());
            var json = state.ToJson();
            if (json == _lastJson)
                return;
            _lastJson = json;
            State = state;
            StateChanged?.Invoke(state);
        }

        private OverlayState Current(TowerSettings settings)
        {
            var run = _run;
            var comparison = run?.Comparison;
            var inRun = run != null && !run.Ended;
            var standings = settings.TowerOn && settings.StandingsOn && !inRun
                ? _standings?.State(settings.ClampedStandingsRows, _lastFinish.Value, _accountName(), settings.Appearance, _splitSeq)
                : null;
            var holding = run?.HoldUntil != null && _clock.UtcNow < run.HoldUntil;
            // After the result hold the standings take over, or with Always show and none to show, the tower stays.
            if (!settings.TowerOn || run == null || comparison == null || run.Retired || run.Label == null
                || !(inRun || holding || settings.AlwaysShow && standings == null))
            {
                if (standings != null)
                    return standings;
                return settings.TowerOn && run?.Notice != null && !run.Ended
                    ? OverlayState.WithNotice(OverlaySource.Live, run.Notice, settings.Appearance, _splitSeq)
                    : OverlayState.Hidden(OverlaySource.Live, _splitSeq);
            }

            var phase = comparison.IsFinished ? OverlayPhase.Finished
                : comparison.SplitsDone == 0 ? OverlayPhase.BeforeFirstSplit
                : OverlayPhase.Running;
            var rows = run.Field!.Rows(comparison, run.DriverName ?? _accountName(), settings.TowerOrder);
            var line = run.Field.Line(comparison);
            return new OverlayState(phase, OverlaySource.Live,
                new OverlayStage(run.Label, run.SplitsTotal, comparison.SplitsDone), rows,
                line == null ? null : new OverlayPositionLine(line.Position, line.GoingIn, line.OutOf, _mode!.Among,
                    line.Bound == PlaceBound.OrBetter ? OverlayBound.OrBetter
                    : line.Bound == PlaceBound.OrWorse ? OverlayBound.OrWorse
                    : (OverlayBound?)null),
                _splitSeq, settings.Appearance, _mode!.Mode,
                order: _mode.Mode == OverlayMode.Club && settings.TowerOrder == TowerOrder.StageTime ? OverlayOrder.Stage : OverlayOrder.Rally);
        }

        internal void SetStatus(TowerStatus status)
        {
            if (status.SameAs(Status))
                return;
            Status = status;
            StatusChanged?.Invoke(status);
        }
    }
}
