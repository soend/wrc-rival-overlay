using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>
    /// The app without its windows: it runs the tower through <see cref="TowerCharge"/> in app mode, listens for the
    /// game's telemetry, switches the game's telemetry on and off, watches the game, saves telemetry, checks for
    /// updates and raises the notifications. The window holds one, calls <see cref="StartAsync"/> once and
    /// <see cref="StopAsync"/> on exit, reads <see cref="Status"/> and calls the actions.
    /// <para>
    /// Threads: <see cref="StatusChanged"/> comes from any thread, some of them while Host holds a lock of its own, so
    /// a handler hands the work to its dispatcher without waiting (<c>BeginInvoke</c>, never <c>Invoke</c>) and
    /// returns. <see cref="Status"/> is cheap and safe from any thread. The actions are safe from the UI thread: file
    /// work runs on the thread pool, and the sign-in calls return tasks.
    /// </para>
    /// </summary>
    [SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
        Justification = "The exit is asynchronous: StopAsync disposes what the runner owns, after the hand-over steps it must wait for.")]
    public sealed class AppRunner
    {
        /// <summary>How often the app looks at the game's process, its <c>log.txt</c> and, while needed, its config.</summary>
        public static readonly TimeSpan GameCheckInterval = TimeSpan.FromSeconds(3);

        /// <summary>How often the app looks whether packets stopped.</summary>
        public static readonly TimeSpan QuietCheckInterval = TimeSpan.FromSeconds(1);

        /// <summary>After this long without a packet the status row counts the stage as over.</summary>
        public static readonly TimeSpan NoStageAfter = TimeSpan.FromSeconds(3);

        private readonly AppRunnerParts _parts;
        private readonly Action<string> _log;
        private readonly IClock _clock;
        private readonly Func<TimeSpan, Func<Task>, IDisposable> _startTimer;
        private readonly AppSettingsFile _appSettingsFile;
        private readonly AppNotifications _notifications;
        private readonly SignInSession _signIn;
        private readonly TowerCharge _charge;
        private readonly GameTelemetryConfig _config;
        private readonly TelemetryPortPicker _picker;
        private readonly GameState _game;
        private readonly TelemetrySaver _saver;
        private readonly TelemetryAssembler _assembler = new TelemetryAssembler();
        private readonly UpdateChecker _updates;
        private readonly TestTowerPreview _preview;
        private readonly DateTimeOffset _startedAt;

        // Guards the state the status is made from. Taken after _gameLock, never before it.
        private readonly object _lock = new object();
        private AppSettings _appSettings;
        private bool _appSettingsDirty;
        private GameTelemetryStatus? _telemetry;
        private GameTelemetryState? _writeFailedIn;
        private bool _portBlocked;
        private bool _gameRunning;
        private bool _restartNeeded;
        private bool _receiving;
        private DateTimeOffset _lastPacket;
        private readonly HashSet<PacketRejection> _rejectionsLogged = new HashSet<PacketRejection>();
        private bool _packetFailureLogged;
        private readonly HashSet<string> _tickFailuresLogged = new HashSet<string>();
        private OverlayHost? _host;

        // GameState is not thread safe: the listener's thread notes packets while the game check reads it.
        private readonly object _gameLock = new object();

        // One telemetry step at a time: the config, the listener and the game check.
        private readonly SemaphoreSlim _telemetryGate = new SemaphoreSlim(1, 1);
        private IDisposable? _listener;
        private int? _listeningPort;
        private int? _blockedPortLogged;
        private string? _checkProblemLogged;

        private readonly object _saveLock = new object();

        private readonly object _runLock = new object();
        private Task? _start;
        private Task? _stop;
        private IDisposable? _gameTimer;
        private IDisposable? _quietTimer;

        public AppRunner(AppRunnerParts parts)
        {
            _parts = parts;
            _log = parts.Log;
            _clock = parts.Clock;
            _startedAt = _clock.UtcNow;
            _startTimer = parts.StartTimer ?? ((interval, tick) => new Timer(_ => _ = tick(), null, interval, interval));
            var paths = parts.Paths;
            _appSettingsFile = new AppSettingsFile(paths.AppSettingsFile, _log);
            _appSettings = _appSettingsFile.Load();
            _notifications = new AppNotifications(parts.Notifier, () => AppSettingsNow().TrayNoticeShown,
                () => ChangeAppSettings(s => s.TrayNoticeShown = true), _log);
            _signIn = new SignInSession(parts.Tokens, parts.RaceNet, _clock, _log, new TokenStore(paths.SignInFile, parts.Protector),
                parts.SignInBrowser, _notifications.SignInNeeded, SignInSession.AppNotificationLead);
            _signIn.LineChanged += OnSignInLine;
            _charge = new TowerCharge(null, new SharedSettingsFile(paths.SettingsFile, _log), FirstFill, _signIn, parts.RaceNet,
                _clock, parts.Listen, _log, new SplitsCache(paths.SplitsFolder), paths.RaceNetSavesFolder, parts.StartTimer,
                new RunStart());
            _charge.ChargeChanged += OnChargeChanged;
            _config = new GameTelemetryConfig(parts.GameFolders);
            _picker = new TelemetryPortPicker(CanOpen);
            _game = new GameState(parts.GameFolders, parts.Processes, _appSettings.LastConfigChangeUtc);
            _saver = new TelemetrySaver(paths.TelemetrySavesFolder, parts.LocalNow, _log) { On = _appSettings.SaveTelemetry };
            _updates = new UpdateChecker(parts.ReleaseVersion, parts.UpdateHttp ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
                paths.UpdateNotifiedFile, _notifications.UpdateFound, _log);
            _updates.Found += _ => RaiseStatusChanged();
            _preview = new TestTowerPreview(() => _charge.Settings, parts.Listen, _log);
        }

        /// <summary>Raised on any thread when anything in <see cref="Status"/> may have changed.</summary>
        public event Action? StatusChanged;

        /// <summary>The app's folders, for the Open folder buttons: the logs, the telemetry saves and the RaceNet saves.</summary>
        public PluginPaths Paths => _parts.Paths;

        /// <summary>What the Dashboard and the tray show now. Made fresh on each read, from any thread.</summary>
        public AppStatus Status => AppStatus.Of(State());

        /// <summary>
        /// Starts the app: takes charge of the tower, which reads <c>settings.json</c> (filled from SimHub's copy on the
        /// first start), waits a few seconds for the web port while a plugin stands down, reloads <c>signin.dat</c> and
        /// checks the sign-in, then serves the page, or waits while another program holds the port. Then the local test
        /// preview, the game's telemetry config and port, the game check, and the update check. Runs on the thread pool,
        /// so the window need not wait for it. Later calls return the same task.
        /// </summary>
        public Task StartAsync()
        {
            lock (_runLock)
            {
                if (_stop != null)
                    return _start ?? Task.CompletedTask;
                return _start ??= Task.Run(StartCoreAsync);
            }
        }

        /// <summary>
        /// The exit, after which the window drops the app's running signal: stops the timers and the telemetry port,
        /// saves <c>app.json</c>, then stops renewing, lets a renewal under way finish, saves the token and the
        /// settings, and closes the web port last. Waits for a start under way first. Later calls return the same task.
        /// </summary>
        public Task StopAsync()
        {
            // On the thread pool, so the caller's thread neither waits for the files and the port nor gets events.
            lock (_runLock)
                return _stop ??= Task.Run(StopCoreAsync);
        }

        /// <summary>The status row's "Switch telemetry on": writes the app's entries on their port or a free one.</summary>
        public Task SwitchTelemetryOn() => ChangeTelemetryAsync("switching telemetry on", status =>
        {
            var keep = status.Port is int port && port >= 1 && port <= 65535 && !status.OtherEntryPorts.Contains(port) && CanOpen(port);
            _config.SwitchOn(keep ? status.Port!.Value : _picker.Pick(status.OtherEntryPorts));
            return true;
        });

        /// <summary>The status row's "Move to a free port".</summary>
        public Task MoveTelemetryToFreePort() => ChangeTelemetryAsync("moving telemetry to a free port", status =>
        {
            _config.MoveToPort(_picker.Pick(status.OtherEntryPorts));
            return true;
        });

        /// <summary>"Remove from the game's config": deletes the app's entries and its structure file.</summary>
        public Task RemoveTelemetry() => ChangeTelemetryAsync("removing telemetry from the game's config", _ =>
        {
            _config.Remove();
            return false;
        });

        /// <summary>"Sign in to RaceNet". The task ends with the sign-in line once the window has closed.</summary>
        public Task<string> SignInAsync(CancellationToken cancellationToken = default) => _charge.SignInWithWindowAsync(cancellationToken);

        /// <summary>"Sign out", which signs out both hosts.</summary>
        public Task<string> SignOutAsync(CancellationToken cancellationToken = default) => _charge.SignOutAsync(cancellationToken);

        /// <summary>"Tower on", on the Dashboard and in the tray menu.</summary>
        public void SetTowerOn(bool on) => _charge.ChangeSettings(s => s.TowerOn = on);

        /// <summary>"Show test tower" on the browser source. Does nothing while the app does not serve the tower.</summary>
        public void ShowTestTower(bool on)
        {
            var host = _charge.InCharge && !_charge.WebPortTaken ? _charge.CurrentHost : null;
            if (host != null)
                host.ShowTestTower = on;
        }

        /// <summary>Changes the shared settings. A new web port is tried at once.</summary>
        public void ChangeSettings(Action<PluginSettings> change) => _charge.ChangeSettings(change);

        public void ResetAppearance() => _charge.ResetAppearance();

        /// <summary>
        /// Which step of the test tower the Appearance tab's picture shows: 0 to 4 for the stage, from before the
        /// first split to the finish, or <see cref="TestTowerPreview.StandingsStep"/>.
        /// </summary>
        public void ShowPreviewStep(int step)
        {
            _preview.Show(step);
            RaiseStatusChanged();
        }

        /// <summary>"Load my clubs". Fails with a reason while the app does not serve the tower.</summary>
        public Task<RaceNetResult<IReadOnlyList<ClubMembership>>> LoadClubsAsync(CancellationToken cancellationToken = default)
        {
            var host = _charge.InCharge && !_charge.WebPortTaken ? _charge.CurrentHost : null;
            return host?.LoadClubsAsync(cancellationToken) ?? Task.FromResult(RaceNetResult<IReadOnlyList<ClubMembership>>.Failed(
                RaceNetFailure.Request, "the app does not serve the tower while another program holds its port"));
        }

        /// <summary>Changes <c>app.json</c>: the window's place, Save telemetry. Saved on the thread pool.</summary>
        public void ChangeAppSettings(Action<AppSettings> change)
        {
            bool saveTelemetry;
            lock (_lock)
            {
                var copy = _appSettings.Clone();
                change(copy);
                _appSettings = copy;
                _appSettingsDirty = true;
                saveTelemetry = copy.SaveTelemetry;
            }
            _saver.On = saveTelemetry;
            _ = Task.Run(SaveAppSettings);
            RaiseStatusChanged();
        }

        /// <summary>The window tells whether it sits in the tray, which decides the notifications.</summary>
        public void SetInTray(bool inTray)
        {
            if (inTray)
                _notifications.EnteredTray();
            else
                _notifications.LeftTray();
        }

        /// <summary>The state <see cref="Status"/> is made from. Tests read it directly.</summary>
        internal AppState State()
        {
            var host = _charge.CurrentHost;
            var settings = _charge.Settings;
            var webPortTaken = _charge.WebPortTaken;
            var state = new AppState
            {
                Starting = _charge.Starting,
                WebPortTaken = webPortTaken,
                WebPort = webPortTaken ? _charge.WebPort : settings.Port,
                SignInPhase = _signIn.Phase,
                SignInLine = _signIn.Line,
                AccountName = _signIn.AccountName,
                Tower = host?.TowerStatus,
                HostStatusLine = host?.StatusLine ?? "",
                HostStatusTone = host?.StatusTone ?? StatusTone.Idle,
                TowerOn = settings.TowerOn,
                TestTowerShowing = host?.ShowTestTower ?? false,
                Update = _updates.Available,
                BrowserSourceAddress = _charge.BrowserSourceAddress,
                TestPreviewAddress = _preview.Address,
                TestPreviewStep = _preview.Step,
                CanSignIn = _charge.CanSignIn,
                CanSignOut = _charge.CanSignOut,
                Settings = settings,
            };
            lock (_lock)
            {
                state.Telemetry = _telemetry?.State;
                state.TelemetryPort = _telemetry?.Port;
                state.TelemetryPortBlocked = _portBlocked;
                state.ConfigWriteFailed = _writeFailedIn != null && _writeFailedIn == _telemetry?.State;
                state.RestartNeeded = _restartNeeded;
                state.GameRunning = _gameRunning;
                state.ReceivingPackets = _receiving;
                state.AppSettings = _appSettings.Clone();
            }
            return state;
        }

        private async Task StartCoreAsync()
        {
            _log("Starting, version " + _parts.VersionLine + ".");
            await _charge.StartAsync().ConfigureAwait(false);
            // An exit that came during the start tears down what is there. Nothing more is started for it.
            if (IsStopping)
                return;
            _preview.Start();
            await _telemetryGate.WaitAsync().ConfigureAwait(false);
            try
            {
                CheckConfig();
                EnsureListener();
                CheckGame();
            }
            finally
            {
                _telemetryGate.Release();
            }
            lock (_runLock)
            {
                if (_stop != null)
                    return;
                _gameTimer = _startTimer(GameCheckInterval, () => TimerTickAsync("The game check", GameCheckAsync));
                _quietTimer = _startTimer(QuietCheckInterval, () => TimerTickAsync("The packet check", QuietCheck));
                // Under the same lock, so an exit that has begun never starts the update check. It cannot be stopped.
                _updates.Start();
            }
            RaiseStatusChanged();
        }

        private async Task StopCoreAsync()
        {
            // The start may be waiting a few seconds for the web port. The exit does not wait for that.
            _charge.EndPortWait();
            Task? start;
            lock (_runLock)
                start = _start;
            if (start != null)
            {
                try
                {
                    await start.ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    _log("The start failed: " + e);
                }
            }
            IDisposable? gameTimer, quietTimer;
            lock (_runLock)
            {
                gameTimer = _gameTimer;
                quietTimer = _quietTimer;
                _gameTimer = _quietTimer = null;
            }
            gameTimer?.Dispose();
            quietTimer?.Dispose();
            await _telemetryGate.WaitAsync().ConfigureAwait(false);
            try
            {
                CloseListener();
            }
            finally
            {
                _telemetryGate.Release();
            }
            SaveAppSettings();
            // Stops renewing, lets a renewal finish, saves the token and settings.json, and closes the web port last.
            await _charge.StopAsync().ConfigureAwait(false);
            _preview.Dispose();
            _saver.Dispose();
            _charge.Dispose();
            _signIn.Dispose();
            _log("Stopped.");
        }

        private PluginSettings? FirstFill()
        {
            string? folder;
            try
            {
                folder = _parts.SimHub.FindFolder();
            }
            catch (Exception e)
            {
                _log("Looking for SimHub failed: " + e.GetType().Name + ": " + e.Message);
                folder = null;
            }
            if (folder == null)
            {
                _log("SimHub was not found. Starting with the default settings.");
                return null;
            }
            var settings = SimHubSettingsFile.Read(folder);
            _log(settings == null
                ? "SimHub has no settings saved for the plugin. Starting with the default settings."
                : "Took the settings SimHub saved for the plugin.");
            return settings;
        }

        private bool IsStopping
        {
            get
            {
                lock (_runLock)
                    return _stop != null;
            }
        }

        private Task ChangeTelemetryAsync(string what, Func<GameTelemetryStatus, bool> change) => Task.Run(async () =>
        {
            await _telemetryGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (IsStopping)
                    return;
                // The picker must not find the app's own listener on the port it probes.
                CloseListener();
                var failed = false;
                try
                {
                    if (change(_config.Check()))
                        NoteChange();
                }
                catch (Exception e) when (e is GameConfigException || e is InvalidOperationException || e is ArgumentException)
                {
                    _log("Telemetry: " + what + " failed: " + e.Message);
                    failed = true;
                }
                CheckConfig();
                lock (_lock)
                    _writeFailedIn = failed ? _telemetry?.State : null;
                EnsureListener();
                CheckGame();
            }
            finally
            {
                _telemetryGate.Release();
            }
            RaiseStatusChanged();
        });

        /// <summary>The app changed its entries now: the game needs a restart if it runs, and app.json keeps the time.</summary>
        private void NoteChange()
        {
            var now = _clock.UtcNow.UtcDateTime;
            lock (_gameLock)
                _game.NoteChange(now);
            ChangeAppSettings(s => s.LastConfigChangeUtc = now);
        }

        /// <summary>
        /// One timer tick: nothing once the exit has begun, as a tick the thread pool had queued may still come. A
        /// failure is logged once until a tick works again, and never leaves the tick's task faulted.
        /// </summary>
        private async Task TimerTickAsync(string what, Func<Task> tick)
        {
            if (IsStopping)
                return;
            try
            {
                await tick().ConfigureAwait(false);
                lock (_lock)
                    _tickFailuresLogged.Remove(what);
            }
            catch (Exception e)
            {
                bool first;
                lock (_lock)
                    first = _tickFailuresLogged.Add(what);
                if (first)
                    _log(what + " failed: " + e);
            }
        }

        private async Task GameCheckAsync()
        {
            bool changed;
            await _telemetryGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (IsStopping)
                    return;
                var before = Fingerprint();
                bool wasRunning;
                lock (_lock)
                    wasRunning = _gameRunning;
                CheckGame();
                bool recheck;
                lock (_lock)
                    recheck = _telemetry?.State != GameTelemetryState.InPlace || (_gameRunning && !wasRunning);
                // A first-run folder, a damaged config or entries another tool removed: the game's start is when it matters.
                if (recheck)
                    CheckConfig();
                EnsureListener();
                changed = !Equals(before, Fingerprint());
            }
            finally
            {
                _telemetryGate.Release();
            }
            if (changed)
                RaiseStatusChanged();
        }

        private Task QuietCheck()
        {
            if (IsStopping)
                return Task.CompletedTask;
            bool changed;
            lock (_lock)
            {
                changed = _receiving && _clock.UtcNow - _lastPacket > NoStageAfter;
                if (changed)
                    _receiving = false;
            }
            if (changed)
                RaiseStatusChanged();
            return Task.CompletedTask;
        }

        private (GameTelemetryState?, int?, bool, GameTelemetryState?, bool, bool) Fingerprint()
        {
            lock (_lock)
                return (_telemetry?.State, _telemetry?.Port, _portBlocked, _writeFailedIn, _gameRunning, _restartNeeded);
        }

        /// <summary>Reads the game's config. Called under the telemetry gate.</summary>
        private void CheckConfig()
        {
            GameTelemetryStatus status;
            try
            {
                status = _config.Check();
            }
            catch (GameConfigException e)
            {
                // A file another program holds. The state stays as it was, and the next check tries again.
                if (_checkProblemLogged != e.Message)
                    _log("Telemetry: reading the game's config failed: " + e.Message);
                _checkProblemLogged = e.Message;
                return;
            }
            _checkProblemLogged = null;
            lock (_lock)
            {
                if (_writeFailedIn != null && _writeFailedIn != status.State)
                    _writeFailedIn = null;
                _telemetry = status;
            }
        }

        /// <summary>Listens on the entries' port while they are in place, and nowhere otherwise. Called under the telemetry gate.</summary>
        private void EnsureListener()
        {
            int? want;
            lock (_lock)
                want = _telemetry?.State == GameTelemetryState.InPlace ? _telemetry.Port : null;
            if (_listener != null && _listeningPort == want)
                return;
            CloseListener();
            var blocked = false;
            if (want is int port)
            {
                var listener = _parts.OpenTelemetry(port, OnDatagram, out var error);
                if (listener == null)
                {
                    blocked = true;
                    if (_blockedPortLogged != port)
                        _log("Telemetry: " + error);
                    _blockedPortLogged = port;
                }
                else
                {
                    _listener = listener;
                    _listeningPort = port;
                    _blockedPortLogged = null;
                    _log($"Telemetry: listening on port {port}.");
                }
            }
            lock (_lock)
                _portBlocked = blocked;
        }

        private void CloseListener()
        {
            var listener = _listener;
            _listener = null;
            _listeningPort = null;
            listener?.Dispose();
        }

        /// <summary>Looks at the game's process and log. Called under the telemetry gate.</summary>
        private void CheckGame()
        {
            lock (_gameLock)
            {
                var game = _game.Check();
                lock (_lock)
                {
                    _gameRunning = game.IsGameRunning;
                    _restartNeeded = game.RestartNeeded;
                }
            }
        }

        private bool CanOpen(int port)
        {
            var listener = _parts.OpenTelemetry(port, _ => { }, out _);
            listener?.Dispose();
            return listener != null;
        }

        /// <summary>Each datagram, on the listener's thread. Nothing may escape from here, or the app ends.</summary>
        private void OnDatagram(byte[] datagram)
        {
            try
            {
                // The wall clock can step back after the start. A save holds no negative time.
                _saver.Write(Math.Max(0, (long)(_clock.UtcNow - _startedAt).TotalMilliseconds), datagram);
                var result = PacketDecoder.Decode(datagram);
                if (result.Packet == null)
                {
                    bool first;
                    lock (_lock)
                        first = _rejectionsLogged.Add(result.Rejection!.Value);
                    if (first)
                        _log("Telemetry: ignored a packet, and further ones like it: " + result.Reason);
                    return;
                }
                bool changed;
                lock (_gameLock)
                {
                    _game.NotePacket();
                    lock (_lock)
                    {
                        changed = !_receiving || _restartNeeded;
                        _receiving = true;
                        _restartNeeded = false;
                        _lastPacket = _clock.UtcNow;
                    }
                }
                var sample = _assembler.Add(result.Packet);
                if (sample != null)
                    _charge.Push(sample);
                if (changed)
                    RaiseStatusChanged();
            }
            catch (Exception e)
            {
                bool first;
                lock (_lock)
                {
                    first = !_packetFailureLogged;
                    _packetFailureLogged = true;
                }
                if (first)
                    _log("Telemetry: handling a packet failed: " + e);
            }
        }

        private void OnChargeChanged()
        {
            var host = _charge.CurrentHost;
            lock (_lock)
            {
                if (!ReferenceEquals(host, _host))
                {
                    if (_host != null)
                    {
                        _host.StatusLineChanged -= OnHostLine;
                        _host.SettingsChanged -= OnHostSettings;
                        _host.TestTowerChanged -= OnTestTower;
                    }
                    if (host != null)
                    {
                        host.StatusLineChanged += OnHostLine;
                        host.SettingsChanged += OnHostSettings;
                        host.TestTowerChanged += OnTestTower;
                    }
                    _host = host;
                }
            }
            RaiseStatusChanged();
        }

        private void OnHostLine(string line) => RaiseStatusChanged();

        private void OnHostSettings(PluginSettings settings)
        {
            _preview.Refresh();
            RaiseStatusChanged();
        }

        private void OnTestTower(bool on) => RaiseStatusChanged();

        private void OnSignInLine(string line)
        {
            if (_signIn.Phase != SignInPhase.NeedsSignIn)
                _notifications.SignInSettled();
            RaiseStatusChanged();
        }

        private AppSettings AppSettingsNow()
        {
            lock (_lock)
                return _appSettings.Clone();
        }

        private void SaveAppSettings()
        {
            lock (_saveLock)
            {
                AppSettings settings;
                lock (_lock)
                {
                    if (!_appSettingsDirty)
                        return;
                    _appSettingsDirty = false;
                    settings = _appSettings.Clone();
                }
                try
                {
                    _appSettingsFile.Save(settings);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    _log("app.json could not be saved: " + e.Message);
                }
            }
        }

        private void RaiseStatusChanged()
        {
            var handlers = StatusChanged;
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
                    _log("A window failed to follow a status change: " + e);
                }
            }
        }
    }
}
