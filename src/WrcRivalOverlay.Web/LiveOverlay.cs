using System;
using System.Threading;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Stages;
using WrcRivalOverlay.Core.Telemetry;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Core.Tower;

namespace WrcRivalOverlay.Web
{
    /// <summary>
    /// The whole way from telemetry to the overlay page: the RaceNet client, the <see cref="RivalTower"/>, the
    /// <see cref="OverlayFeed"/> and the <see cref="OverlayServer"/> that sends its state, plus a refresh once a second
    /// so the result hold ends when samples stop. The plugin and the replay host each make one, so both run the same
    /// pipeline.
    /// <para>
    /// A port that cannot be opened is not an exception: it shows in <see cref="ServerError"/>, and
    /// <see cref="ServerChanged"/> is raised. Events can come from any thread, some of them under the tower's lock, so
    /// handlers must return quickly and must not call back into this.
    /// </para>
    /// </summary>
    public sealed class LiveOverlay : IDisposable
    {
        private readonly Func<int, IOverlayListener> _listen;
        private readonly Action<string> _log;
        private readonly TimeSpan _refreshEvery;
        private readonly RivalTower _tower;
        private readonly OverlayFeed _feed;

        // Guards the server. Never held while calling into the tower or the feed, which raise their events under
        // their own locks and then take this one.
        private readonly object _serverLock = new object();
        private OverlayServer? _server;
        private string? _serverError;
        private Timer? _timer;
        private bool _disposed;

        /// <param name="settings">Read again on every use, so changes apply at once.</param>
        /// <param name="accountName">The Driver's name for their row until a board lists them. Read again on every use.</param>
        /// <param name="listen">Opens the listener for a port.</param>
        /// <param name="refreshEvery">How often the tower is refreshed when no sample comes.</param>
        /// <param name="splitsCache">Where splits are kept between runs, or null for none.</param>
        /// <param name="previousRally">The rally matched last in an earlier run, as saved from <see cref="Identifier"/>.</param>
        public LiveOverlay(IRaceNetTransport transport, IAccessTokenProvider tokens, IClock clock, Func<TowerSettings> settings,
            Func<string> accountName, Func<int, IOverlayListener> listen, TimeSpan refreshEvery, Action<string>? log = null,
            SplitsCache? splitsCache = null, PreviousRally? previousRally = null)
        {
            _listen = listen;
            _refreshEvery = refreshEvery;
            _log = log ?? (_ => { });
            Client = new RaceNetClient(transport, tokens, clock, splitsCache);
            Identifier = new StageIdentifier(Client, previousRally);
            _tower = new RivalTower(Client, Identifier, clock, settings, accountName, log);
            _tower.StatusChanged += _ => StatusChanged?.Invoke();
            _feed = new OverlayFeed(_tower, clock, settings, log);
            _feed.Changed += OnFeedState;
            _feed.TestTowerChanged += on => TestTowerChanged?.Invoke(on);
        }

        /// <summary>Raised when the tower's status changes.</summary>
        public event Action? StatusChanged;

        /// <summary>Raised after the server started, moved or failed to.</summary>
        public event Action? ServerChanged;

        /// <summary>Raised when the test tower turns on or off, including when a run the tower follows turns it off.</summary>
        public event Action<bool>? TestTowerChanged;

        /// <summary>The one RaceNet client, so other calls, like the settings screen's list of clubs, share its pacing and lists.</summary>
        public RaceNetClient Client { get; }

        /// <summary>Finds the club rally stage. Its <see cref="StageIdentifier.PreviousRallyChanged"/> is for saving.</summary>
        public StageIdentifier Identifier { get; }

        /// <summary>The live tower, for its events and its pending RaceNet work. Samples go through <see cref="Push"/>.</summary>
        public RivalTower Tower => _tower;

        public TowerStatus Status => _tower.Status;

        /// <summary>Why the page is not being served, or null while it is.</summary>
        public string? ServerError
        {
            get
            {
                lock (_serverLock)
                    return _serverError;
            }
        }

        /// <summary>The port being served, or null when the server is not running.</summary>
        public int? Port
        {
            get
            {
                lock (_serverLock)
                    return _server?.Port;
            }
        }

        public bool ShowTestTower
        {
            get => _feed.ShowTestTower;
            set => _feed.ShowTestTower = value;
        }

        /// <summary>Serves on <paramref name="port"/>, sends the current state, and starts the refresh.</summary>
        public void Start(int port)
        {
            Serve(port);
            lock (_serverLock)
            {
                if (_disposed || _timer != null)
                    return;
                _timer = new Timer(_ => Tick(), null, _refreshEvery, _refreshEvery);
            }
        }

        /// <summary>Moves the server to <paramref name="port"/>, closing the one before. The page reconnects by itself.</summary>
        public void Serve(int port)
        {
            lock (_serverLock)
            {
                if (_disposed)
                    return;
                _server?.Dispose();
                _server = null;
                try
                {
                    _server = OverlayServer.Start(_listen(port), OverlayPage.Html);
                    _serverError = null;
                    _server.Publish(_feed.State);
                    _log($"Serving the overlay at http://127.0.0.1:{_server.Port}/");
                }
                catch (Exception e)
                {
                    _serverError = $"The overlay page could not be served on port {port}: {e.Message}";
                    _log(_serverError);
                }
            }
            ServerChanged?.Invoke();
        }

        /// <summary>Takes one telemetry sample.</summary>
        public void Push(TelemetrySample sample) => _tower.Push(sample);

        /// <summary>Re-reads the settings and the clock. Call it after a setting changes.</summary>
        public void Refresh()
        {
            _tower.Refresh();
            _feed.Refresh();
        }

        public void Dispose()
        {
            lock (_serverLock)
            {
                if (_disposed)
                    return;
                _disposed = true;
                _timer?.Dispose();
            }
            _tower.Dispose();
            _feed.Dispose();
            lock (_serverLock)
            {
                _server?.Dispose();
                _server = null;
            }
        }

        private void Tick()
        {
            try
            {
                _tower.Refresh();
            }
            catch (Exception e)
            {
                _log("Refresh failed: " + e);
            }
        }

        private void OnFeedState(OverlayState state)
        {
            lock (_serverLock)
                _server?.Publish(state);
        }
    }
}
