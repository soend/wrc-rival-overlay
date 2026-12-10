using System.Threading;

namespace WrcRivalOverlay.Host
{
    /// <summary>
    /// The start of one run of a host's program: the app from its start to its exit, or SimHub from its start to its
    /// exit. <see cref="Take"/> answers true once, so what belongs to the start of a run happens once in it. The app
    /// makes one when it starts. The plugin keeps one for the whole run of SimHub, since SimHub makes a new plugin
    /// object on every game change.
    /// </summary>
    public sealed class RunStart
    {
        private int _taken;

        /// <summary>True the first time it is asked, false ever after. Safe from any thread.</summary>
        public bool Take() => Interlocked.Exchange(ref _taken, 1) == 0;
    }
}
