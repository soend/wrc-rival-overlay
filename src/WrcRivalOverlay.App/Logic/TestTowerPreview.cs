using System;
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
            var first = TestTower.Sequence(settings.ToAppearance(), TimeSpan.FromSeconds(settings.ResultHoldSeconds), StandingsRows(settings))
                .First(step => step.State.Phase != OverlayPhase.Hidden);
            Publish(first.State);
            var tower = new TestTower(_clock, () => Settings().ToAppearance(), () => TimeSpan.FromSeconds(Settings().ResultHoldSeconds),
                () => StandingsRows(Settings()));
            _ = tower.RunAsync(Publish, _stop.Token).ContinueWith(t =>
            {
                if (t.IsFaulted)
                    _log("The local test preview stopped: " + t.Exception?.GetBaseException().Message);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        /// <summary>Shows the current appearance on the step showing now. Call it after a settings change.</summary>
        public void Refresh()
        {
            // Read before taking the lock: the settings come from TowerCharge, which has a lock of its own.
            var appearance = Settings().ToAppearance();
            lock (_lock)
            {
                var state = _state;
                if (state?.Appearance == null || _server == null)
                    return;
                _state = new OverlayState(state.Phase, state.Source, state.Stage, state.Rows, state.PositionLine, state.SplitSeq,
                    appearance, state.Mode ?? OverlayMode.Club, state.Notice, state.Order ?? OverlayOrder.Rally, state.Standings);
                _server.Publish(_state);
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

        /// <summary>Takes each test tower state but the hidden ones, so the last one shown stays up through a pause.</summary>
        private void Publish(OverlayState state)
        {
            if (state.Phase == OverlayPhase.Hidden)
                return;
            lock (_lock)
            {
                if (_server == null)
                    return;
                _state = state;
                _server.Publish(state);
            }
        }

        private PluginSettings Settings() => _settings().Normalized();

        private static int? StandingsRows(PluginSettings settings) => settings.StandingsOn ? settings.StandingsRows : (int?)null;
    }
}
