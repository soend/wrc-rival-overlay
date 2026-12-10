using System;
using System.Collections.Generic;
using System.Linq;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Web;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>
    /// The Appearance tab's local test preview: one step of the test tower with the current settings, served by a
    /// second <see cref="OverlayServer"/> on a loopback port of its own. The stream's browser source address never
    /// carries it, so editing the look never puts a test tower on stream. It ignores Tower on, so the picture always
    /// has a tower to show.
    /// <para>
    /// The step is the Driver's choice and stays up until they choose another: before the first split, one of the
    /// splits, the finish, or the rally standings. The standings show whether or not Rally standings is on, so the
    /// Driver can look at the board before switching it on.
    /// </para>
    /// <para>
    /// A settings change shows at once. When the step that is up cannot show the change, the preview goes to one
    /// that can: to the rally standings for the standings settings, and back to the stage for Rivals per side and
    /// Tower order.
    /// </para>
    /// </summary>
    public sealed class TestTowerPreview : IDisposable
    {
        /// <summary>The step that shows the rally standings. The steps before it are the stage's, from 0, before the first split, to the finish.</summary>
        public const int StandingsStep = 5;

        /// <summary>
        /// The step shown first, the second split. It has every rival on it and stage gaps that differ from the
        /// overall ones, so Rivals per side and Tower order both show there.
        /// </summary>
        public const int FullTowerStep = 2;

        private readonly Func<PluginSettings> _settings;
        private readonly Func<int, IOverlayListener> _listen;
        private readonly Action<string> _log;
        private readonly object _lock = new object();
        private OverlayServer? _server;
        private OverlayState? _state;
        private bool _disposed;
        private int _step = FullTowerStep;

        // The stage step last up, to go back to from the standings.
        private int _stageStep = FullTowerStep;
        private PluginSettings? _shownFor;

        /// <param name="settings">Read again for every state, so changes show at once.</param>
        /// <param name="listen">Opens the listener. Asked for port 0, any free port.</param>
        public TestTowerPreview(Func<PluginSettings> settings, Func<int, IOverlayListener> listen, Action<string> log)
        {
            _settings = settings;
            _listen = listen;
            _log = log;
        }

        /// <summary>The page's address, or null before it serves or when it could not.</summary>
        public string? Address { get; private set; }

        /// <summary>The step that is up: 0 to 4 for the stage, or <see cref="StandingsStep"/>.</summary>
        public int Step
        {
            get
            {
                lock (_lock)
                    return _step;
            }
        }

        /// <summary>For tests: the state served now.</summary>
        internal OverlayState? State
        {
            get
            {
                lock (_lock)
                    return _state;
            }
        }

        /// <summary>Opens a free port and shows the first step. A failure is logged and leaves <see cref="Address"/> null.</summary>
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
            // Read outside the lock: the settings come from TowerCharge, which has a lock of its own.
            var settings = Settings();
            lock (_lock)
            {
                _shownFor = settings;
                PublishLocked(settings);
            }
        }

        /// <summary>Puts another step up, the Driver's choice. A step out of range is held to the nearest.</summary>
        public void Show(int step)
        {
            var settings = Settings();
            lock (_lock)
            {
                GoToLocked(Math.Max(0, Math.Min(StandingsStep, step)));
                PublishLocked(settings);
            }
        }

        /// <summary>
        /// Shows the current settings on the step that is up, or on a step that can show what changed. Call it after
        /// a settings change.
        /// </summary>
        public void Refresh()
        {
            var settings = Settings();
            lock (_lock)
            {
                var before = _shownFor;
                if (before == null)
                    return;
                _shownFor = settings;

                var onStandings = _step == StandingsStep;
                var rivalsChanged = before.RivalsPerSide != settings.RivalsPerSide;
                var orderChanged = before.TowerOrder != settings.TowerOrder;
                if (before.StandingsRows != settings.StandingsRows || (settings.StandingsOn && !before.StandingsOn))
                    GoToLocked(StandingsStep);
                else if (onStandings && (rivalsChanged || orderChanged || (before.StandingsOn && !settings.StandingsOn)))
                    GoToLocked(_stageStep);
                // Before the first split nobody has a stage gap, so both orders look the same there.
                if (orderChanged && _step == 0)
                    GoToLocked(FullTowerStep);
                PublishLocked(settings);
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
        }

        private void GoToLocked(int step)
        {
            _step = step;
            if (step != StandingsStep)
                _stageStep = step;
        }

        private void PublishLocked(PluginSettings settings)
        {
            if (_server == null)
                return;
            _state = Steps(settings)[_step];
            _server.Publish(_state);
        }

        /// <summary>
        /// The test tower's steps without the hidden ones: before the first split, the splits, the finish, then the
        /// standings, which are here whether or not Rally standings is on.
        /// </summary>
        private static List<OverlayState> Steps(PluginSettings settings) =>
            TestTower.Sequence(settings.ToAppearance(), TimeSpan.FromSeconds(settings.ResultHoldSeconds), settings.StandingsRows,
                    settings.RivalsPerSide, settings.TowerOrder)
                .Select(step => step.State)
                .Where(state => state.Phase != OverlayPhase.Hidden)
                .ToList();

        private PluginSettings Settings() => _settings().Normalized();
    }
}
