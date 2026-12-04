using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.Rivals;

namespace WrcRivalOverlay.Core.Tower
{
    /// <summary>
    /// One run of a stage the tower follows, from its start to the next start: what is held for it, and the calls a
    /// <see cref="RunMode"/> makes on the tower while it loads. Everything here is read and changed under
    /// <see cref="Lock"/>, after checking <see cref="IsCurrent"/>.
    /// </summary>
    [SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
        Justification = "Neither CancellationTokenSource has a timer or linked tokens, so Dispose would free nothing. Token throws once disposed, and calls from an older run can still be reading it.")]
    internal sealed class StageRun
    {
        private readonly RivalTower _tower;
        private readonly CancellationTokenSource _cancel = new CancellationTokenSource();
        private readonly CancellationTokenSource _retrying = new CancellationTokenSource();

        public StageRun(RivalTower tower)
        {
            _tower = tower;
        }

        /// <summary>The tower's lock. RaceNet results are applied under it.</summary>
        public object Lock => _tower.Lock;

        /// <summary>False once a newer run has started. Read under <see cref="Lock"/>.</summary>
        public bool IsCurrent => _tower.IsCurrent(this) && !_cancel.IsCancellationRequested;

        public CancellationToken Token => _cancel.Token;

        /// <summary>
        /// The <c>retryUntil</c> for this run's RaceNet calls. Cancelled at the finish, at a retirement, and when a newer
        /// run starts, so calls made after that try once.
        /// </summary>
        public CancellationToken RetryUntil => _retrying.Token;

        /// <summary>The background work, the loading first.</summary>
        public List<Task> Work { get; } = new List<Task>();

        /// <summary>The tower's header label. Null until the stage is known, and the tower stays hidden until then.</summary>
        public string? Label { get; set; }

        /// <summary>Who the Driver is placed among. Null until the boards it comes from are held.</summary>
        public Field? Field { get; set; }

        public string? DriverId { get; set; }

        public string? DriverName { get; set; }

        public IReadOnlyList<Rival>? Rivals { get; set; }

        public HeldSplits? Held { get; set; }

        public int SplitsTotal { get; set; }

        public StageComparison? Comparison { get; set; }

        public long? FinishMs { get; set; }

        /// <summary>Every split time the game sent in the run, set at the finish.</summary>
        public IReadOnlyList<long>? GameSplitsMs { get; set; }

        /// <summary>The run's header label, or a stand-in while the stage is not known, for the log.</summary>
        public string LogLabel => Label ?? "Stage";

        public void Log(string line) => _tower.Log(line);

        public DateTimeOffset? HoldUntil { get; set; }

        public bool Retired { get; set; }

        /// <summary>A message shown in the tower's place until the run ends, while the tower cannot show.</summary>
        public string? Notice { get; private set; }

        public bool Ended => FinishMs != null || Retired;

        public IReadOnlyList<string> RivalNames => Rivals?.Select(r => r.DisplayName).ToList() ?? new List<string>();

        /// <summary>The status line as it stands.</summary>
        public TowerStatus Status => _tower.Status;

        public void SetStatus(TowerStatus status) => _tower.SetStatus(status);

        public void Publish() => _tower.Publish();

        /// <summary>Makes <paramref name="board"/> the one shown between stages from now on.</summary>
        public void ShowStandingsAfter(StandingsBoard board) => _tower.ShowStandingsAfter(board);

        /// <summary>Shows <paramref name="text"/> on stream in the tower's place until the run ends, and publishes.</summary>
        public void ShowNotice(string text)
        {
            Notice = text;
            Publish();
        }

        /// <summary>
        /// Takes the rivals and the splits already held for them. The comparison starts once any rival has splits, and
        /// the state is published.
        /// </summary>
        public void RivalsPicked(IReadOnlyList<Rival> rivals, HeldSplits held)
        {
            Rivals = rivals;
            Held = held;
            if (rivals.Any(r => held.Get(r.WrcPlayerId) != null))
                _tower.StartComparison(this);
            Publish();
        }

        /// <summary>Takes one rival's fetched splits, null when RaceNet has none.</summary>
        public void SplitsArrived(string wrcPlayerId, IReadOnlyList<long>? splits)
        {
            Held!.Add(wrcPlayerId, splits);
            if (splits == null)
                return;
            if (Comparison == null)
                _tower.StartComparison(this);
            else
                Comparison.RivalSplitsArrived(wrcPlayerId, splits);
            Publish();
        }

        /// <summary>
        /// The Driver's stage time as RaceNet recorded it. While the result still shows, the tower switches to it when it
        /// differs from the game's.
        /// </summary>
        public void RecordedFinish(long stageTimeMs)
        {
            if (stageTimeMs == FinishMs || !_tower.IsHolding(this))
                return;
            FinishMs = stageTimeMs;
            Comparison?.Finished(stageTimeMs);
        }

        /// <summary>Stops retrying failed RaceNet calls: the stage is over, so the rivals' splits no longer matter as much.</summary>
        public void StopRetrying() => _retrying.Cancel();

        public void Cancel()
        {
            _retrying.Cancel();
            _cancel.Cancel();
        }

        /// <summary>
        /// For work that should finish even after a newer run starts: cancelled only when the tower is thrown away.
        /// </summary>
        public CancellationToken LastingToken => _tower.DisposedToken;

        /// <summary>Keeps work that a newer run does not stop. <see cref="RivalTower.Pending"/> still waits for it.</summary>
        public void TrackLasting(Task task) => _tower.TrackLasting(task);

        /// <summary>Keeps the task, and swallows the cancellation a newer run causes.</summary>
        public void Track(Task task) =>
            Work.Add(task.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default));
    }
}
