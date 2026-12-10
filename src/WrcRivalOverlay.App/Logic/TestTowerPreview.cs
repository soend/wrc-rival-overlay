using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Web;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>
    /// The Appearance tab's local test preview: the test tower with the current appearance, served by a second
    /// <see cref="OverlayServer"/> on a loopback port of its own. The stream's browser source address never carries
    /// it, so editing the look never puts a test tower on stream. It skips the test tower's hidden pauses and ignores
    /// Tower on, so the picture always has a tower to show.
    /// <para>
    /// A settings change shows at once on the state showing. When that state cannot show the change, the preview goes
    /// to one that can: to the rally standings for the standings settings, and to a split with every rival on it for
    /// Rivals per side and Tower order.
    /// </para>
    /// </summary>
    public sealed class TestTowerPreview : IDisposable
    {
        private readonly IClock _clock;
        private readonly Func<PluginSettings> _settings;
        private readonly Func<int, IOverlayListener> _listen;
        private readonly Action<string> _log;
        private readonly object _lock = new object();
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private OverlayServer? _server;
        private OverlayState? _state;
        private bool _disposed;

        // Which of the shown steps is up, and the wait that ends it. A change that sends the preview to another
        // step sets _moved and ends the wait, and the loop then shows _index again instead of the step after it.
        private int _index;
        private bool _moved;
        private CancellationTokenSource? _wait;
        private PluginSettings? _shownFor;

        // The second split has every rival on it and stage gaps that differ from the overall ones, so both
        // Rivals per side and Tower order show there.
        private const int FullTowerStep = 2;

        /// <param name="settings">Read again for every state, so changes show at once.</param>
        /// <param name="listen">Opens the listener. Asked for port 0, any free port.</param>
        public TestTowerPreview(IClock clock, Func<PluginSettings> settings, Func<int, IOverlayListener> listen, Action<string> log)
        {
            _clock = clock;
            _settings = settings;
            _listen = listen;
            _log = log;
        }

        /// <summary>The page's address, or null before it serves or when it could not.</summary>
        public string? Address { get; private set; }

        /// <summary>For tests: the state served now.</summary>
        internal OverlayState? State
        {
            get
            {
                lock (_lock)
                    return _state;
            }
        }

        /// <summary>Opens a free port and starts the test tower. A failure is logged and leaves <see cref="Address"/> null.</summary>
        public void Start()
        {
            OverlayServer server;
            try
            {
                server = OverlayServer.Start(_listen(0), OverlayPage.Html);
            }
            catch (Exception e)
            {
                _log("The local test preview could not be served: " + e.Message);
                return;
            }
            lock (_lock)
            {
                if (_disposed)
                {
                    server.Dispose();
                    return;
                }
                _server = server;
                Address = OverlayHost.AddressFor(server.Port);
            }
            var settings = Settings();
            lock (_lock)
            {
                _shownFor = settings;
                PublishLocked(Shown(settings)[0].State);
            }
            _ = RunAsync(_stop.Token).ContinueWith(t =>
            {
                if (t.IsFaulted)
                    _log("The local test preview stopped: " + t.Exception?.GetBaseException().Message);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        /// <summary>
        /// Shows the current settings on the step showing now, or on a step that can show what changed. Call it after
        /// a settings change.
        /// </summary>
        public void Refresh()
        {
            // Read before taking the lock: the settings come from TowerCharge, which has a lock of its own.
            var settings = Settings();
            var steps = Shown(settings);
            CancellationTokenSource? ended = null;
            lock (_lock)
            {
                var before = _shownFor;
                if (_state == null || _server == null || before == null)
                    return;
                _shownFor = settings;

                var standings = steps.Count - 1;
                var hasStandings = steps[standings].State.Phase == OverlayPhase.Standings;
                var showsTower = _index >= 1 && _index <= Splits;
                var index = _index;
                if (hasStandings && (!before.StandingsOn || before.StandingsRows != settings.StandingsRows))
                    index = standings;
                else if (!showsTower && (before.RivalsPerSide != settings.RivalsPerSide || before.TowerOrder != settings.TowerOrder))
                    index = FullTowerStep;
                else if (index >= steps.Count)
                    index = 0; // The standings were up and are now switched off.

                if (index != _index)
                {
                    _index = index;
                    _moved = true;
                    ended = _wait;
                }
                PublishLocked(steps[index].State);
            }
            // Outside the lock: the loop may go on from here on this thread, and it reads the settings.
            try
            {
                ended?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The wait ended by itself in the meantime, and the loop saw _moved.
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed)
                    return;
                _disposed = true;
                _server?.Dispose();
                _server = null;
            }
            _stop.Cancel();
        }

        /// <summary>Shows the steps one after another, each for its time, and starts again after the last.</summary>
        private async Task RunAsync(CancellationToken stop)
        {
            while (true)
            {
                stop.ThrowIfCancellationRequested();
                var steps = Shown(Settings());
                TestTowerStep step;
                CancellationTokenSource wait;
                lock (_lock)
                {
                    if (_index >= steps.Count)
                        _index = 0;
                    _moved = false;
                    step = steps[_index];
                    wait = _wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    PublishLocked(step.State);
                }
                try
                {
                    await _clock.Delay(step.Duration, wait.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                {
                    // Refresh moved the preview to another step. It shows from the top of the loop.
                }
                lock (_lock)
                {
                    _wait = null;
                    if (!_moved)
                        _index++;
                }
                wait.Dispose();
            }
        }

        private const int Splits = 4;

        /// <summary>The test tower's steps without the hidden ones: before the first split, the splits, the finish, and the standings when they are on.</summary>
        private static List<TestTowerStep> Shown(PluginSettings settings) =>
            TestTower.Sequence(settings.ToAppearance(), TimeSpan.FromSeconds(settings.ResultHoldSeconds), StandingsRows(settings),
                    settings.RivalsPerSide, settings.TowerOrder)
                .Where(step => step.State.Phase != OverlayPhase.Hidden)
                .ToList();

        private void PublishLocked(OverlayState state)
        {
            if (_server == null)
                return;
            _state = state;
            _server.Publish(state);
        }

        private PluginSettings Settings() => _settings().Normalized();

        private static int? StandingsRows(PluginSettings settings) => settings.StandingsOn ? settings.StandingsRows : (int?)null;
    }
}
