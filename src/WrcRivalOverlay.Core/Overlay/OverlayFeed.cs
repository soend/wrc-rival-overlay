using System;
using System.Threading;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Core.Tower;

namespace WrcRivalOverlay.Core.Overlay
{
    /// <summary>
    /// The state the overlay page is sent: the live tower's, or the test tower's while it shows. "Tower on" covers the
    /// test tower too, so the Driver can try the switch with it, and a run the tower follows starting turns the test
    /// tower off. The plugin and the replay host each serve one.
    /// <para>
    /// <see cref="Changed"/> and <see cref="TestTowerChanged"/> can be raised on any thread, some of them under the
    /// tower's lock, so handlers must return quickly and must not call back into the feed or the tower.
    /// </para>
    /// </summary>
    public sealed class OverlayFeed : IDisposable
    {
        private readonly RivalTower _tower;
        private readonly IClock _clock;
        private readonly Func<TowerSettings> _settings;
        private readonly Action<string> _log;

        // Taken after the tower's lock, never before it, so it is never held while calling into the tower.
        private readonly object _lock = new object();
        private CancellationTokenSource? _testTower;
        private OverlayState? _lastTestState;
        private volatile OverlayState _state;
        private bool _disposed;

        /// <param name="settings">Read again on every use, like the tower's.</param>
        /// <param name="log">One line for the log when the test tower stops on an error.</param>
        public OverlayFeed(RivalTower tower, IClock clock, Func<TowerSettings> settings, Action<string>? log = null)
        {
            _tower = tower;
            _clock = clock;
            _settings = settings;
            _log = log ?? (_ => { });
            _state = tower.State;
            tower.StateChanged += OnTowerState;
            tower.RunStarted += () => ShowTestTower = false;
        }

        /// <summary>Raised with the state to send whenever it changes.</summary>
        public event Action<OverlayState>? Changed;

        /// <summary>Raised when the test tower turns on or off, including when a run starting turns it off.</summary>
        public event Action<bool>? TestTowerChanged;

        /// <summary>The state to send now.</summary>
        public OverlayState State => _state;

        public bool ShowTestTower
        {
            get
            {
                lock (_lock)
                    return _testTower != null;
            }
            set
            {
                if (value)
                    StartTestTower();
                else
                    StopTestTower();
            }
        }

        /// <summary>Applies "Tower on" to the test tower's current step at once. Call it when the settings change.</summary>
        public void Refresh()
        {
            lock (_lock)
            {
                if (_testTower != null && _lastTestState != null)
                    Send(UnderMasterSwitch(_lastTestState));
            }
        }

        public void Dispose()
        {
            CancellationTokenSource? test;
            lock (_lock)
            {
                _disposed = true;
                test = _testTower;
                _testTower = null;
            }
            test?.Cancel();
            _tower.StateChanged -= OnTowerState;
        }

        private void OnTowerState(OverlayState state)
        {
            lock (_lock)
            {
                if (_testTower == null)
                    Send(state);
            }
        }

        private void StartTestTower()
        {
            CancellationTokenSource cancel;
            lock (_lock)
            {
                if (_testTower != null || _disposed)
                    return;
                cancel = _testTower = new CancellationTokenSource();
            }
            var test = new TestTower(_clock, () => _settings().Appearance, () => _settings().ClampedResultHold, () =>
            {
                var settings = _settings();
                return settings.StandingsOn ? settings.ClampedStandingsRows : (int?)null;
            }, () => _settings().ClampedRivalsPerSide, () => _settings().TowerOrder);
            void Publish(OverlayState state)
            {
                lock (_lock)
                {
                    if (!ReferenceEquals(_testTower, cancel) || cancel.IsCancellationRequested)
                        return;
                    _lastTestState = state;
                    Send(UnderMasterSwitch(state));
                }
            }
            _ = test.RunAsync(Publish, cancel.Token).ContinueWith(t =>
            {
                if (t.IsFaulted)
                    _log("The test tower stopped: " + t.Exception?.GetBaseException().Message);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            TestTowerChanged?.Invoke(true);
        }

        private void StopTestTower()
        {
            CancellationTokenSource? cancel;
            lock (_lock)
            {
                cancel = _testTower;
                if (cancel == null)
                    return;
                _testTower = null;
                _lastTestState = null;
                Send(_tower.State);
            }
            cancel.Cancel();
            TestTowerChanged?.Invoke(false);
        }

        private OverlayState UnderMasterSwitch(OverlayState state) =>
            _settings().TowerOn ? state : OverlayState.Hidden(state.Source, state.SplitSeq);

        /// <summary>Under the lock, so the states go out in order.</summary>
        private void Send(OverlayState state)
        {
            _state = state;
            Changed?.Invoke(state);
        }
    }
}
