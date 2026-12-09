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
    /// takes the tower back once the app is gone. The app passes no signal and takes charge when it starts. A plugin
    /// that stands down closes the web port last, so the app first waits a few seconds for the port. If another
    /// program, such as an older plugin, still serves on it, the app takes charge without serving and tries the port
    /// again every few seconds.
    /// </para>
    /// <para>
    /// Taking charge reads <c>settings.json</c>, resumes the sign-in session, which reloads <c>signin.dat</c>, then
    /// builds and starts the <see cref="OverlayHost"/>. Standing down suspends the session, which stops renewing,
    /// closes a sign-in window, lets a renewal under way finish and saves the token. Then it raises
    /// <see cref="StandingDown"/>, saves changed settings, and closes the port last, which tells the app it may start.
    /// </para>
    /// <para>
    /// While this host is not in charge, the settings, sign-in and toggle calls do nothing and nothing writes
    /// <c>settings.json</c>. While another program holds the app's web port, <c>settings.json</c> may still be the other
    /// host's: only a new port gets through, and only the port is written. Once the port is free, the app reads
    /// <c>settings.json</c> again and builds a fresh <see cref="OverlayHost"/>, keeping a port the Driver chose
    /// meanwhile. The <see cref="SignInSession"/> is not owned: it outlives this object, as the plugin's lasts the whole
    /// run of SimHub while SimHub makes a new plugin object on every game change.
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

        /// <summary>How often the app tries the web port while it waits for it at its start.</summary>
        public static readonly TimeSpan PortWaitInterval = TimeSpan.FromMilliseconds(500);

        /// <summary>How many tries that wait makes, a few seconds in all, before the app says another program serves on the port.</summary>
        public const int PortWaitTries = 8;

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
        private readonly RunStart? _runStart;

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
        // The Driver changed the port in the app since the host was built. That port survives reading settings.json again.
        private bool _keepPort;

        // The app's exit, which ends its first wait for the port at once.
        private readonly CancellationTokenSource _exit = new CancellationTokenSource();

        // A port the app opened to see whether it is free, handed to the host when it asks for that port.
        private readonly object _listenLock = new object();
        private (int Port, IOverlayListener Listener)? _opened;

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
        /// <param name="runStart">
        /// The start of this run of the host's program. The first host built with the port free in a run forgets the
        /// pinned club, so the tower searches all the clubs again. Null never forgets it.
        /// </param>
        public TowerCharge(IAppSignal? appSignal, SharedSettingsFile settingsFile, Func<PluginSettings?> firstFill,
            SignInSession signIn, IRaceNetTransport transport, IClock clock, Func<int, IOverlayListener> listen,
            Action<string> log, SplitsCache? splitsCache = null, string? savesFolder = null,
            Func<TimeSpan, Func<Task>, IDisposable>? startTimer = null, RunStart? runStart = null)
        {
            _runStart = runStart;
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

        /// <summary>
        /// Whether this host runs the tower. The app does once its first wait for the web port is over, also while
        /// another program holds the port.
        /// </summary>
        public bool InCharge => _inCharge;

        /// <summary>
        /// Whether the app has yet to take charge: before <see cref="StartAsync"/> and while it waits a few seconds for
        /// the web port. Never in the plugin.
        /// </summary>
        public bool Starting => IsApp && !_inCharge && !_stoodDown && !_disposed && !_exit.IsCancellationRequested;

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
                {
                    // The app has the tower and the settings. A club pinned in it is this run's choice, and the
                    // plugin keeps it when it takes the tower back.
                    _runStart?.Take();
                    await StayDownAsync().ConfigureAwait(false);
                }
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
        /// The app's exit: ends a wait for the port at once, stands down as the plugin does, so the plugin can take
        /// over, and stops trying the port. The app drops its signal after this.
        /// </summary>
        public Task StopAsync()
        {
            EndPortWait();
            return Exclusive(async () =>
            {
                lock (_chargeLock)
                    _stopped = true;
                StopTimers();
                if (_inCharge)
                    await StandDownAsync().ConfigureAwait(false);
            });
        }

        /// <summary>
        /// Ends the app's first wait for the web port at once, and the app does not take charge after it. For an exit
        /// that has to wait for the start before it calls <see cref="StopAsync"/>, which does this too, as does
        /// <see cref="Dispose"/>.
        /// </summary>
        public void EndPortWait() => _exit.Cancel();

        /// <summary>Takes one telemetry sample. Dropped unless this host runs the tower.</summary>
        public void Push(TelemetrySample sample) => Running?.Push(sample);

        /// <summary>
        /// Changes the settings in the host in charge. Does nothing otherwise. While another program holds the app's web
        /// port, only a new port is taken from the change.
        /// </summary>
        public void ChangeSettings(Action<PluginSettings> change)
        {
            bool portChanged;
            lock (_chargeLock)
            {
                var host = _inCharge ? _host : null;
                if (host == null)
                    return;
                var before = host.Settings.Port;
                if (_webPortTaken)
                {
                    // The way out of a port another program keeps. The rest may still be the other host's to change.
                    var wanted = host.Settings;
                    change(wanted);
                    var port = wanted.Normalized().Port;
                    if (port != before)
                        host.ChangeSettings(s => s.Port = port);
                }
                else
                {
                    host.ChangeSettings(change);
                }
                portChanged = host.Settings.Port != before;
                if (portChanged)
                    _keepPort = true;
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
            EndPortWait();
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
            var settings = LoadSettings();
            var portFree = true;
            if (IsApp)
            {
                lock (_chargeLock)
                {
                    _lastSettings = settings;
                    _webPort = settings.Port;
                }
                // The sign-in waits until the port is free, so the app never races a plugin on signin.dat.
                portFree = TryOpen(settings.Port);
                if (!portFree)
                {
                    _log($"Port {settings.Port} is in use. Waiting a few seconds for it to be free.");
                    portFree = await WaitForPortAsync(settings.Port).ConfigureAwait(false);
                    if (_disposed || _exit.IsCancellationRequested)
                    {
                        ReleaseOpened();
                        return;
                    }
                    if (portFree)
                        (settings, portFree) = ReloadSettings(settings.Port, keepPort: false);
                }
                if (!portFree)
                    _log($"Another program serves on port {settings.Port}. Waiting for it to be free.");
            }
            await StartHostAsync(settings, portFree).ConfigureAwait(false);
        }

        private PluginSettings LoadSettings() => _settingsFile.LoadOrCreate(_firstFill).Normalized();

        /// <summary>
        /// Tries <paramref name="port"/> every <see cref="PortWaitInterval"/>, <see cref="PortWaitTries"/> times. True
        /// once it is open, false when the tries run out or the app exits.
        /// </summary>
        private async Task<bool> WaitForPortAsync(int port)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            // A tick runs under this lock, so once the wait is over no tick opens the port behind it.
            var tickLock = new object();
            var over = false;
            var tries = 0;
            var timer = _startTimer(PortWaitInterval, () =>
            {
                lock (tickLock)
                {
                    if (over)
                        return Task.CompletedTask;
                    if (TryOpen(port))
                        done.TrySetResult(true);
                    else if (++tries >= PortWaitTries)
                        done.TrySetResult(false);
                }
                return Task.CompletedTask;
            });
            try
            {
                using (_exit.Token.Register(() => done.TrySetResult(false)))
                    return await done.Task.ConfigureAwait(false);
            }
            finally
            {
                lock (tickLock)
                    over = true;
                timer.Dispose();
            }
        }

        /// <summary>
        /// Reads <c>settings.json</c> again once the app has opened <paramref name="openedPort"/>, because the program
        /// that held it, the plugin standing down, saved its settings before it let go. With
        /// <paramref name="keepPort"/>, the port the Driver chose in the app stays and is saved. If the settings name
        /// another port, that one is tried instead. Returns the settings and whether their port is open.
        /// </summary>
        private (PluginSettings Settings, bool PortFree) ReloadSettings(int openedPort, bool keepPort)
        {
            var settings = LoadSettings();
            if (keepPort && settings.Port != openedPort)
            {
                settings.Port = openedPort;
                try
                {
                    // Under the lock the host's saves take, so the host this one replaces never writes at the same time.
                    lock (_chargeLock)
                        _settingsFile.Save(settings);
                }
                catch (Exception e)
                {
                    _log("Saving the settings failed: " + e.Message);
                }
            }
            if (settings.Port == openedPort)
                return (settings, true);
            ReleaseOpened();
            return (settings, TryOpen(settings.Port));
        }

        /// <summary>
        /// Builds a fresh host from <paramref name="settings"/> in place of the one before. With the port free, it
        /// reloads <c>signin.dat</c> first and serves on the port <see cref="TryOpen"/> opened. Otherwise it waits for
        /// the port, which another program holds. Returns whether the host serves.
        /// </summary>
        private async Task<bool> StartHostAsync(PluginSettings settings, bool portFree)
        {
            if (portFree)
                await _signIn.ResumeAsync().ConfigureAwait(false);
            else
                await _signIn.SuspendAsync().ConfigureAwait(false);
            // Disposed meanwhile: the step that holds the gate closes the host and the port it opened when it ends.
            if (_disposed)
                return false;
            // Only with the port free: while another program holds it, settings.json may still be that program's.
            if (portFree && _runStart != null && _runStart.Take())
                ForgetPinnedClub(settings);
            OverlayHost? host = null;
            host = new OverlayHost(settings, _transport, _signIn, _clock, Listen, s => Save(host!, s), _log,
                _splitsCache, _savesFolder);
            OverlayHost? replaced;
            lock (_chargeLock)
            {
                replaced = _host;
                _host = host;
                _writer = host;
                _webPort = settings.Port;
                _webPortTaken = !portFree;
                _keepPort = false;
                _inCharge = true;
                _stoodDown = false;
            }
            // The host replaced waited for the port and is no longer the writer, so it closes without saving.
            replaced?.Dispose();
            host.Start();
            if (portFree)
                StopRetry();
            else
                StartRetry();
            ChargeChanged?.Invoke();
            return portFree;
        }

        /// <summary>
        /// A pinned club is a choice for one session. Left over from the last one, it would keep the tower on that club
        /// while the Driver races in another, so each run of the program starts on "Any of my clubs".
        /// </summary>
        private void ForgetPinnedClub(PluginSettings settings)
        {
            if (settings.PinnedClubId == null)
                return;
            settings.PinnedClubId = null;
            settings.PinnedClubName = null;
            _log("A club was still pinned from last time. Forgot it, so the tower searches all the clubs again.");
            try
            {
                // Under the lock the host's saves take, so the host this one replaces never writes at the same time.
                lock (_chargeLock)
                    _settingsFile.Save(settings);
            }
            catch (Exception e)
            {
                _log("Saving the settings failed: " + e.Message);
            }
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
            var port = host.Settings.Port;
            if (_webPortTaken)
            {
                if (TryOpen(port))
                {
                    var (settings, portFree) = ReloadSettings(port, keepPort: true);
                    await StartHostAsync(settings, portFree).ConfigureAwait(false);
                    return;
                }
                _webPort = port;
                _log($"Another program serves on port {port}. Waiting for it to be free.");
                ChargeChanged?.Invoke();
            }
            else if (!host.IsServing)
            {
                _log($"Another program serves on port {port}. Waiting for it to be free.");
                lock (_chargeLock)
                {
                    _webPort = port;
                    _webPortTaken = true;
                }
                await _signIn.SuspendAsync().ConfigureAwait(false);
                StartRetry();
                ChargeChanged?.Invoke();
            }
        }

        private Task RetryPortAsync() => Exclusive(async () =>
        {
            var host = _inCharge && _webPortTaken ? _host : null;
            if (host == null)
                return;
            var port = host.Settings.Port;
            if (!TryOpen(port))
                return;
            bool keepPort;
            lock (_chargeLock)
                keepPort = _keepPort;
            var (settings, portFree) = ReloadSettings(port, keepPort);
            if (await StartHostAsync(settings, portFree).ConfigureAwait(false))
                _log($"Port {settings.Port} is free now.");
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

        /// <summary>
        /// The host's listen: the port opened while checking it, if it asks for that one, or a new listener. While
        /// another program holds the web port, the host binds nothing, so no port is served before the sign-in is
        /// resumed. The retry opens the port in order.
        /// </summary>
        private IOverlayListener Listen(int port)
        {
            lock (_listenLock)
            {
                var opened = _opened;
                _opened = null;
                if (opened != null)
                {
                    if (opened.Value.Port == port && !_webPortTaken)
                        return opened.Value.Listener;
                    opened.Value.Listener.Dispose();
                }
            }
            if (_webPortTaken)
                throw new InvalidOperationException($"The app tries port {port} in a moment.");
            return _listen(port);
        }

        private void ReleaseOpened()
        {
            lock (_listenLock)
            {
                _opened?.Listener.Dispose();
                _opened = null;
            }
        }

        /// <summary>
        /// The host's save. Only the host in charge writes, and not after it stood down. While another program holds the
        /// web port, only the port goes into <c>settings.json</c> as it is on disk.
        /// </summary>
        private void Save(OverlayHost host, PluginSettings settings)
        {
            lock (_chargeLock)
            {
                if (!ReferenceEquals(_writer, host))
                    return;
                if (!_webPortTaken)
                {
                    _settingsFile.Save(settings);
                    return;
                }
                var saved = _settingsFile.Load();
                if (saved.Port == settings.Port)
                    return;
                saved.Port = settings.Port;
                _settingsFile.Save(saved);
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
            ReleaseOpened();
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
