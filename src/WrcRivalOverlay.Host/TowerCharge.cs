using System;
using System.Threading;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Telemetry;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Web;

namespace WrcRivalOverlay.Host
{
    /// <summary>Tells the plugin whether the app is running. The app's named Windows signal in the plugin.</summary>
    public interface IAppSignal
    {
        bool AppIsRunning();
    }

    /// <summary>
    /// Decides which host runs the tower, and runs it through an <see cref="OverlayHost"/> while this host is in charge.
    /// <para>
    /// The plugin passes the app's signal. It looks for the app every two seconds, stands down while the app runs and
    /// takes the tower back once the app is gone. The app passes no signal: it is always in charge, but waits while
    /// another program, such as an older plugin, serves on the web port.
    /// </para>
    /// <para>
    /// Taking charge reads <c>settings.json</c>, resumes the sign-in session, which reloads <c>signin.dat</c>, then
    /// builds and starts the <see cref="OverlayHost"/>. Standing down suspends the session, which stops renewing,
    /// closes a sign-in window, lets a renewal under way finish and saves the token. Then it raises
    /// <see cref="StandingDown"/>, saves changed settings, and closes the port last, which tells the app it may start.
    /// </para>
    /// <para>
    /// While this host is not in charge, or waits for the port, the settings, sign-in and toggle calls do nothing and
    /// nothing writes <c>settings.json</c>. The <see cref="SignInSession"/> is not owned: it outlives this object, as
    /// the plugin's lasts the whole run of SimHub while SimHub makes a new plugin object on every game change.
    /// </para>
    /// <para>
    /// <see cref="ChargeChanged"/> and <see cref="StandingDown"/> come from a timer thread or from the thread that
    /// called in. Handlers must return quickly and hand any window work to their dispatcher.
    /// </para>
    /// </summary>
    public sealed class TowerCharge : IDisposable
    {
        /// <summary>The notice on the plugin's screen while it stands down.</summary>
        public const string StandDownNotice =
            "The WRC rival tower app is running and serves the tower. Change settings and sign in there. Close the app to hand the tower back to SimHub.";

        /// <summary>The plugin's status line while it stands down.</summary>
        public const string StandDownStatusLine = "The WRC rival tower app serves the tower.";

        /// <summary>How often the plugin looks for the app.</summary>
        public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

        /// <summary>How often the app tries a web port another program holds.</summary>
        public static readonly TimeSpan PortRetryInterval = TimeSpan.FromSeconds(3);

        private readonly IAppSignal? _appSignal;
        private readonly SharedSettingsFile _settingsFile;
        private readonly Func<PluginSettings?> _firstFill;
        private readonly SignInSession _signIn;
        private readonly IRaceNetTransport _transport;
        private readonly IClock _clock;
        private readonly Func<int, IOverlayListener> _listen;
        private readonly Action<string> _log;
        private readonly SplitsCache? _splitsCache;
        private readonly string? _savesFolder;
        private readonly Func<TimeSpan, Func<Task>, IDisposable> _startTimer;

        // One hand-over step at a time: taking charge, standing down, the port wait and stopping.
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

        // Guards who is in charge and who may write settings.json, so a change lands before a stand-down or not at all.
        private readonly object _chargeLock = new object();
        private OverlayHost? _host;
        private OverlayHost? _writer;
        private PluginSettings _lastSettings = new PluginSettings();
        private volatile bool _inCharge;
        private volatile bool _stoodDown;
        private volatile bool _webPortTaken;
        private volatile int _webPort;

        // A port the app opened to see whether it is free, handed to the host when it asks for that port.
        private readonly object _listenLock = new object();
        private (int Port, IOverlayListener Listener)? _opened;
        // Set while a host starts on a port the app found taken, so the host does not bind it before the sign-in
        // is resumed. The retry opens it in order.
        private bool _refuseListen;

        private IDisposable? _pollTimer;
        private IDisposable? _retryTimer;
        private bool _stopped;
        private volatile bool _disposed;

        /// <param name="appSignal">
        /// The plugin passes the app's signal and stands down while the app runs. The app passes null.
        /// </param>
        /// <param name="firstFill">The settings to make <c>settings.json</c> from when there is none, or null for the defaults.</param>
        /// <param name="signIn">The RaceNet sign-in. Suspended and resumed here, never disposed.</param>
        /// <param name="listen">Opens the listener for a port. Throws when another program holds it.</param>
        /// <param name="log">One line for the host's log.</param>
        /// <param name="savesFolder">Where RaceNet answers go while "Save RaceNet data" is on, or null to never save them.</param>
        /// <param name="startTimer">Starts a repeating callback and returns what stops it. A thread pool timer if null.</param>
        public TowerCharge(IAppSignal? appSignal, SharedSettingsFile settingsFile, Func<PluginSettings?> firstFill,
            SignInSession signIn, IRaceNetTransport transport, IClock clock, Func<int, IOverlayListener> listen,
            Action<string> log, SplitsCache? splitsCache = null, string? savesFolder = null,
            Func<TimeSpan, Func<Task>, IDisposable>? startTimer = null)
        {
            _appSignal = appSignal;
            _settingsFile = settingsFile;
            _firstFill = firstFill;
            _signIn = signIn;
            _transport = transport;
            _clock = clock;
            _listen = listen;
            _log = log;
            _splitsCache = splitsCache;
            _savesFolder = savesFolder;
            _startTimer = startTimer ?? ((interval, tick) => new Timer(_ => _ = tick(), null, interval, interval));
        }

        /// <summary>Raised after this host took charge or stood down, and when the wait for the web port starts or ends.</summary>
        public event Action? ChargeChanged;

        /// <summary>
        /// Raised while standing down, after the sign-in is suspended and before the settings are saved and the port
        /// closes. The host's windows close the preview and any sign-in window.
        /// </summary>
        public event Action? StandingDown;

        /// <summary>Whether this host runs the tower. The app always does once started, also while it waits for the port.</summary>
        public bool InCharge => _inCharge;

        /// <summary>
        /// The host that runs the tower while this one is in charge, or null. A new one is made each time this host
        /// takes charge, so windows read it again on <see cref="ChargeChanged"/>.
        /// </summary>
        public OverlayHost? CurrentHost => _host;

        /// <summary>The current settings, or the last known ones while this host is not in charge.</summary>
        public PluginSettings Settings
        {
            get
            {
                lock (_chargeLock)
                    return _host?.Settings ?? _lastSettings.Clone();
            }
        }

        /// <summary>
        /// Whether this host stood down for the other one and stays down until it takes the tower back. False before
        /// the first decision, so a screen opened that early does not say the other host has the tower.
        /// </summary>
        public bool StoodDown => _stoodDown;

        /// <summary>The browser source address: the host's in charge, or the saved port's while not in charge.</summary>
        public string BrowserSourceAddress => CurrentHost?.BrowserSourceAddress ?? OverlayHost.AddressFor(Settings.Port);

        /// <summary>Whether the app waits because another program serves on <see cref="WebPort"/>.</summary>
        public bool WebPortTaken => _webPortTaken;

        /// <summary>The web port the app waits for, while <see cref="WebPortTaken"/>.</summary>
        public int WebPort => _webPort;

        /// <summary>Whether "Sign in to RaceNet" does anything now.</summary>
        public bool CanSignIn => Running != null && _signIn.CanSignIn;

        /// <summary>Whether "Sign out" does anything now.</summary>
        public bool CanSignOut => Running != null && _signIn.CanSignOut;

        /// <summary>The host while it runs the tower: in charge and serving, or null.</summary>
        private OverlayHost? Running => _inCharge && !_webPortTaken ? _host : null;

        private bool IsApp => _appSignal == null;

        /// <summary>
        /// Takes charge, or in the plugin stands down at once when the app runs, then starts looking for the app. The
        /// returned task ends once the first decision is made. The plugin need not wait for it.
        /// </summary>
        public async Task StartAsync()
        {
            await Exclusive(async () =>
            {
                if (_appSignal != null && AppIsRunning() == true)
                    await StayDownAsync().ConfigureAwait(false);
                else
                    await TakeChargeAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
            lock (_chargeLock)
            {
                if (_appSignal != null && !_disposed && !_stopped && _pollTimer == null)
                    _pollTimer = _startTimer(PollInterval, PollAsync);
            }
        }

        /// <summary>
        /// The app's exit: stands down as the plugin does, so the plugin can take over, and stops trying the port. The
        /// app drops its signal after this.
        /// </summary>
        public Task StopAsync() => Exclusive(async () =>
        {
            lock (_chargeLock)
                _stopped = true;
            StopTimers();
            if (_inCharge)
                await StandDownAsync().ConfigureAwait(false);
        });

        /// <summary>Takes one telemetry sample. Dropped unless this host runs the tower.</summary>
        public void Push(TelemetrySample sample) => Running?.Push(sample);

        /// <summary>Changes the settings in the host in charge. Does nothing otherwise.</summary>
        public void ChangeSettings(Action<PluginSettings> change)
        {
            bool portChanged;
            lock (_chargeLock)
            {
                var host = _inCharge ? _host : null;
                if (host == null)
                    return;
                var before = host.Settings.Port;
                host.ChangeSettings(change);
                portChanged = host.Settings.Port != before;
            }
            if (portChanged && IsApp)
                _ = Exclusive(FollowPortAsync);
        }

        /// <summary>The "Toggle rival tower" action. Does nothing while this host is not in charge.</summary>
        public void ToggleTower() => ChangeSettings(s => s.TowerOn = !s.TowerOn);

        public void ResetAppearance() => ChangeSettings(s => s.ResetAppearance());

        /// <summary>The "Sign in to RaceNet" button. Returns the sign-in line, at once while this host does not run the tower.</summary>
        public Task<string> SignInWithWindowAsync(CancellationToken cancellationToken = default) =>
            Running?.SignInWithWindowAsync(cancellationToken) ?? Task.FromResult(_signIn.Line);

        /// <summary>The "Sign out" button. Returns the sign-in line, at once while this host does not run the tower.</summary>
        public Task<string> SignOutAsync(CancellationToken cancellationToken = default) =>
            Running?.SignOutAsync(cancellationToken) ?? Task.FromResult(_signIn.Line);

        /// <summary>
        /// Stops looking for the app and disposes the host, saving changed settings, as the plugin's <c>End</c> does
        /// before SimHub makes the next plugin object. The sign-in session is left as it is.
        /// </summary>
        public void Dispose()
        {
            lock (_chargeLock)
            {
                if (_disposed)
                    return;
                _disposed = true;
            }
            StopTimers();
            // A hand-over step under way closes the host itself when it ends.
            if (!_gate.Wait(0))
                return;
            try
            {
                CloseOnDispose();
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task PollAsync()
        {
            if (_appSignal == null)
                return;
            await Exclusive(async () =>
            {
                var app = AppIsRunning();
                if (app == true && _inCharge)
                {
                    _log("The WRC rival tower app is running. Handing the tower over to it.");
                    await StandDownAsync().ConfigureAwait(false);
                }
                else if (app == false && !_inCharge)
                {
                    _log("The WRC rival tower app is gone. Taking the tower back.");
                    await TakeChargeAsync().ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        }

        private bool? AppIsRunning()
        {
            try
            {
                return _appSignal!.AppIsRunning();
            }
            catch (Exception e)
            {
                _log("Looking for the WRC rival tower app failed: " + e.GetType().Name + ": " + e.Message);
                return null;
            }
        }

        private async Task TakeChargeAsync()
        {
            var settings = _settingsFile.LoadOrCreate(_firstFill).Normalized();
            var portFree = true;
            if (IsApp)
            {
                // The sign-in waits until the port is free, so the app never races an older plugin on signin.dat.
                portFree = TryOpen(settings.Port);
                if (!portFree)
                    _log($"Another program serves on port {settings.Port}. Waiting for it to be free.");
            }
            if (portFree)
                await _signIn.ResumeAsync().ConfigureAwait(false);
            else
                await _signIn.SuspendAsync().ConfigureAwait(false);
            if (_disposed)
                return;
            OverlayHost? host = null;
            host = new OverlayHost(settings, _transport, _signIn, _clock, Listen, s => Save(host!, s), _log,
                _splitsCache, _savesFolder);
            lock (_chargeLock)
            {
                _host = host;
                _writer = host;
                _webPort = settings.Port;
                _webPortTaken = !portFree;
                _inCharge = true;
                _stoodDown = false;
            }
            if (portFree)
            {
                host.Start();
            }
            else
            {
                lock (_listenLock)
                    _refuseListen = true;
                try
                {
                    host.Start();
                }
                finally
                {
                    lock (_listenLock)
                        _refuseListen = false;
                }
                StartRetry();
            }
            ChargeChanged?.Invoke();
        }

        private async Task StandDownAsync()
        {
            OverlayHost? host;
            lock (_chargeLock)
            {
                _inCharge = false;
                host = _host;
            }
            StopRetry();
            await _signIn.SuspendAsync().ConfigureAwait(false);
            RaiseStandingDown();
            if (host != null)
            {
                host.SaveChanges();
                lock (_chargeLock)
                {
                    _writer = null;
                    _lastSettings = host.Settings;
                }
                host.Dispose();
            }
            lock (_chargeLock)
            {
                _host = null;
                _webPortTaken = false;
                _stoodDown = true;
            }
            ChargeChanged?.Invoke();
        }

        /// <summary>Raises <see cref="StandingDown"/> to each handler. A handler that throws is logged, so the port still closes.</summary>
        private void RaiseStandingDown()
        {
            var handlers = StandingDown;
            if (handlers == null)
                return;
            foreach (Action handler in handlers.GetInvocationList())
            {
                try
                {
                    handler();
                }
                catch (Exception e)
                {
                    _log("Closing a window for the hand-over failed: " + e);
                }
            }
        }

        /// <summary>The plugin starting while the app runs: nothing to hand over, but the sign-in is the app's.</summary>
        private async Task StayDownAsync()
        {
            _log("The WRC rival tower app is running. It serves the tower.");
            await _signIn.SuspendAsync().ConfigureAwait(false);
            var settings = _settingsFile.Load();
            lock (_chargeLock)
            {
                _lastSettings = settings;
                _stoodDown = true;
            }
            ChargeChanged?.Invoke();
        }

        /// <summary>After a port change in the app: start or stop waiting for the port.</summary>
        private async Task FollowPortAsync()
        {
            var host = _inCharge ? _host : null;
            if (host == null)
                return;
            if (host.IsServing && _webPortTaken)
            {
                await _signIn.ResumeAsync().ConfigureAwait(false);
                StopRetry();
                _webPortTaken = false;
                ChargeChanged?.Invoke();
            }
            else if (!host.IsServing)
            {
                _webPort = host.Settings.Port;
                _log($"Another program serves on port {_webPort}. Waiting for it to be free.");
                if (!_webPortTaken)
                {
                    _webPortTaken = true;
                    await _signIn.SuspendAsync().ConfigureAwait(false);
                    StartRetry();
                }
                ChargeChanged?.Invoke();
            }
        }

        private Task RetryPortAsync() => Exclusive(async () =>
        {
            var host = _inCharge && _webPortTaken ? _host : null;
            if (host == null || !TryOpen(host.Settings.Port))
                return;
            await _signIn.ResumeAsync().ConfigureAwait(false);
            // Disposed meanwhile: the step that holds the gate closes the host and the port it opened when it ends.
            if (_disposed)
                return;
            if (!host.ServeAgain())
            {
                await _signIn.SuspendAsync().ConfigureAwait(false);
                return;
            }
            _log($"Port {host.Settings.Port} is free now.");
            StopRetry();
            _webPortTaken = false;
            ChargeChanged?.Invoke();
        });

        /// <summary>Opens <paramref name="port"/> for the host's next listen. False when another program holds it.</summary>
        private bool TryOpen(int port)
        {
            IOverlayListener listener;
            try
            {
                listener = _listen(port);
            }
            catch (Exception)
            {
                return false;
            }
            lock (_listenLock)
            {
                _opened?.Listener.Dispose();
                _opened = (port, listener);
            }
            return true;
        }

        /// <summary>The host's listen: the port opened while checking it, if it asks for that one, or a new listener.</summary>
        private IOverlayListener Listen(int port)
        {
            lock (_listenLock)
            {
                var opened = _opened;
                _opened = null;
                if (opened != null)
                {
                    if (opened.Value.Port == port)
                        return opened.Value.Listener;
                    opened.Value.Listener.Dispose();
                }
                if (_refuseListen)
                    throw new InvalidOperationException($"Port {port} is taken. The app tries it again shortly.");
            }
            return _listen(port);
        }

        /// <summary>The host's save. Only the host in charge writes, and not after it stood down.</summary>
        private void Save(OverlayHost host, PluginSettings settings)
        {
            lock (_chargeLock)
            {
                if (ReferenceEquals(_writer, host))
                    _settingsFile.Save(settings);
            }
        }

        private void StartRetry()
        {
            lock (_chargeLock)
            {
                if (_retryTimer == null && !_disposed && !_stopped)
                    _retryTimer = _startTimer(PortRetryInterval, RetryPortAsync);
            }
        }

        private void StopRetry()
        {
            IDisposable? timer;
            lock (_chargeLock)
            {
                timer = _retryTimer;
                _retryTimer = null;
            }
            timer?.Dispose();
        }

        private void StopTimers()
        {
            IDisposable? poll;
            lock (_chargeLock)
            {
                poll = _pollTimer;
                _pollTimer = null;
            }
            poll?.Dispose();
            StopRetry();
        }

        /// <summary>Disposes the host, which saves changed settings first. Called under the gate.</summary>
        private void CloseOnDispose()
        {
            OverlayHost? host;
            lock (_chargeLock)
            {
                host = _host;
                _host = null;
                _inCharge = false;
            }
            host?.Dispose();
            lock (_chargeLock)
                _writer = null;
            lock (_listenLock)
            {
                _opened?.Listener.Dispose();
                _opened = null;
            }
        }

        /// <summary>Runs one hand-over step after any other has finished. A failure is logged, not thrown.</summary>
        private async Task Exclusive(Func<Task> step)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!_disposed && !_stopped)
                    await step().ConfigureAwait(false);
            }
            catch (Exception e)
            {
                _log("The hand-over failed: " + e);
            }
            finally
            {
                _gate.Release();
            }
            // Dispose may have come while this step held the gate and left the closing to it. Whoever gets the gate
            // first closes the host, so it is never left open.
            if (_disposed && _gate.Wait(0))
            {
                try
                {
                    CloseOnDispose();
                }
                finally
                {
                    _gate.Release();
                }
            }
        }
    }
}
