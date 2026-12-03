using System.Threading.Tasks;
using WrcRivalOverlay.Core.Overlay;

namespace WrcRivalOverlay.Core.Tower
{
    /// <summary>
    /// What differs between a club rally stage and a Time Trial run: what to fetch at the start, who the Driver is
    /// placed among, who the rivals are, the words on the status line, and what follows the finish. The tower makes one
    /// for each run it follows and keeps the rest: the lock, the stage events, the comparison and the state it publishes.
    /// </summary>
    internal abstract class RunMode
    {
        protected RunMode(StageRun run)
        {
            Run = run;
        }

        protected StageRun Run { get; }

        public abstract OverlayMode Mode { get; }

        /// <summary>Who the position line counts among, when it is not the usual board.</summary>
        public virtual OverlayAmong? Among => null;

        /// <summary>
        /// Works out the stage and its rivals and fetches what the tower needs, in the order it needs it. It runs in the
        /// background, applies each result under the run's lock, and stops once the run is no longer current.
        /// </summary>
        public abstract Task LoadAsync();

        /// <summary>Under the lock, as the Driver finishes. <see cref="StageRun.FinishMs"/> is set.</summary>
        public virtual void Finished()
        {
        }

        /// <summary>The background work after the finish, once the loading has found the stage.</summary>
        public virtual Task AfterFinishAsync() => Task.CompletedTask;

        /// <summary>The status after a retirement.</summary>
        public abstract TowerStatus Retired();
    }
}
