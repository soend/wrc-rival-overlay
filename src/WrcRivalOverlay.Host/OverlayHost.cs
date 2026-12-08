using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Stages;
using WrcRivalOverlay.Core.Telemetry;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Core.Tower;
using WrcRivalOverlay.Web;

namespace WrcRivalOverlay.Host
{
    /// <summary>
    /// Everything the plugin does apart from talking to SimHub and WPF: the <see cref="LiveOverlay"/> with the tower, the
    /// local web server and the test tower, settings changes, the buttons for the RaceNet sign-in and the lines the
    /// settings screen shows. The plugin
    /// makes one in <c>Init</c>, pushes every sample to it and disposes it in <c>End</c>. It runs on Linux too, so it is
    /// tested there.
    /// <para>
    /// The <see cref="SignInSession"/> outlives the host: SimHub rebuilds the plugin on every game change, and each
    /// new host attaches to the session the plugin keeps for the whole run of SimHub.
    /// </para>
    /// <para>
    /// Its events can be raised on any thread, some of them under the tower's lock, so handlers must return quickly
    /// and must not call back into the host. The settings screen hands them to its dispatcher.
    /// </para>
    /// </summary>
    public sealed class OverlayHost : IDisposable
    {
        public const string DefaultAccountName = SignInText.DefaultAccountName;

        /// <summary>How often the tower is refreshed and changed settings are saved. SimHub sends nothing between stages.</summary>
        public static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

        private readonly SignInSession _signIn;
        private readonly Action<PluginSettings> _save;
        private readonly Action<string> _log;
        private readonly LiveOverlay _overlay;

        private readonly object _settingsLock = new object();

        // One save at a time, so saving now waits for a save the timer has under way. Taken before the settings lock.
        private readonly object _saveLock = new object();
        private PluginSettings _settings;
        private TowerSettings _towerSettings;
        private bool _dirty;

        // Keeps the status and sign-in lines and their events in order when several threads update them.
        private readonly object _lineLock = new object();

        private Timer? _timer;
        private volatile string _statusLine = "";
        private volatile StatusTone _statusTone = StatusTone.Idle;
        private bool _disposed;

        /// <param name="saved">The saved settings, or new ones.</param>
        /// <param name="listen">Opens the listener for a port, <see cref="HttpListenerOverlayListener"/> in the plugin.</param>
        /// <param name="save">Writes the settings. Called from the refresh timer after a change, from <see cref="SaveChanges"/> and on dispose.</param>
        /// <param name="signIn">The RaceNet sign-in. The host uses it for the client's tokens but does not dispose it.</param>
        /// <param name="log">One line for SimHub's log.</param>
        /// <param name="savesFolder">Where RaceNet answers go while "Save RaceNet data" is on, or null to never save them.</param>
        public OverlayHost(PluginSettings saved, IRaceNetTransport transport, SignInSession signIn, IClock clock,
            Func<int, IOverlayListener> listen, Action<PluginSettings> save, Action<string> log,
            SplitsCache? splitsCache = null, string? savesFolder = null)
        {
            _save = save;
            _log = log;
            _settings = saved.Normalized();
            _towerSettings = _settings.ToTowerSettings();
            _signIn = signIn;
            _signIn.LineChanged += OnSignInLine;

            SavesFolder = savesFolder;
            if (savesFolder != null)
                transport = new SavingTransport(transport, savesFolder, () => _towerSettings.SaveRaceNetData, clock, log);
            _overlay = new LiveOverlay(transport, signIn, clock, () => _towerSettings, () => AccountName, listen, RefreshInterval,
                log, splitsCache, _settings.LastRally);
            _overlay.Identifier.PreviousRallyChanged += RememberRally;
            _overlay.StatusChanged += UpdateStatusLine;
            _overlay.ServerChanged += UpdateStatusLine;
            _overlay.TestTowerChanged += on =>
            {
                UpdateStatusLine();
                TestTowerChanged?.Invoke(on);
            };
            UpdateStatusLine();
        }

        /// <summary>Raised with the new status line.</summary>
        public event Action<string>? StatusLineChanged;

        /// <summary>Raised with the new line about the RaceNet sign-in.</summary>
        public event Action<string>? SignInLineChanged;

        /// <summary>Raised after any settings change, including one from the toggle action, with the new settings.</summary>
        public event Action<PluginSettings>? SettingsChanged;

        /// <summary>Raised when the test tower turns on or off, including when a stage the tower follows turns it off.</summary>
        public event Action<bool>? TestTowerChanged;

        /// <summary>For tests: the overlay this host feeds.</summary>
        internal LiveOverlay Overlay => _overlay;

        /// <summary>A copy of the current settings.</summary>
        public PluginSettings Settings
        {
            get
            {
                lock (_settingsLock)
                    return _settings.Clone();
            }
        }

        /// <summary>Where RaceNet answers are saved while "Save RaceNet data" is on, or null if they never are.</summary>
        public string? SavesFolder { get; }

        public string StatusLine => _statusLine;

        /// <summary>What the tower is doing, which <see cref="StatusLine"/> words.</summary>
        public TowerStatus TowerStatus => _overlay.Status;

        /// <summary>The banner colour for <see cref="StatusLine"/>. It is set before <see cref="StatusLineChanged"/> fires.</summary>
        public StatusTone StatusTone => _statusTone;

        public string SignInLine => _signIn.Line;

        public SignInSession SignIn => _signIn;

        public string AccountName => _signIn.AccountName ?? DefaultAccountName;

        /// <summary>The port being served, or the configured one if the server could not start.</summary>
        public int Port => _overlay.Port ?? Settings.Port;

        /// <summary>Whether the page is being served. Not while another program holds the port.</summary>
        public bool IsServing => _overlay.Port != null;

        /// <summary>The address for the Streamlabs browser source.</summary>
        public string BrowserSourceAddress => AddressFor(Port);

        /// <summary>The browser source address for <paramref name="port"/>.</summary>
        public static string AddressFor(int port) => $"http://127.0.0.1:{port}/";

        public bool ShowTestTower
        {
            get => _overlay.ShowTestTower;
            set => _overlay.ShowTestTower = value;
        }

        /// <summary>
        /// Starts serving and the refresh timer, publishes the tower's state once, and starts the sign-in unless an
        /// earlier host already did.
        /// </summary>
        public void Start()
        {
            _overlay.Start(Settings.Port);
            _timer = new Timer(_ => SaveIfChanged(), null, RefreshInterval, RefreshInterval);
            _signIn.Start();
        }

        /// <summary>Tries the configured port again when the page is not being served. Returns whether it is served now.</summary>
        public bool ServeAgain()
        {
            if (!IsServing)
                _overlay.Serve(Settings.Port);
            return IsServing;
        }

        /// <summary>Saves changed settings now rather than within a second. Returns once a save under way has finished too.</summary>
        public void SaveChanges() => SaveIfChanged();

        /// <summary>Takes one telemetry sample. A stage the tower follows starting turns the test tower off.</summary>
        public void Push(TelemetrySample sample) => _overlay.Push(sample);

        /// <summary>Changes the settings. They apply at once and are saved within a second.</summary>
        public void ChangeSettings(Action<PluginSettings> change)
        {
            PluginSettings settings;
            int oldPort;
            lock (_settingsLock)
            {
                oldPort = _settings.Port;
                var copy = _settings.Clone();
                change(copy);
                settings = _settings = copy.Normalized();
                _towerSettings = settings.ToTowerSettings();
                _dirty = true;
            }
            if (settings.Port != oldPort)
                _overlay.Serve(settings.Port);
            _overlay.Refresh();
            UpdateStatusLine();
            SettingsChanged?.Invoke(settings.Clone());
        }

        /// <summary>The "Toggle rival tower" action.</summary>
        public void ToggleTower() => ChangeSettings(s => s.TowerOn = !s.TowerOn);

        public void ResetAppearance() => ChangeSettings(s => s.ResetAppearance());

        /// <summary>The "Sign in to RaceNet" button. Returns the new sign-in line once the window has closed.</summary>
        public async Task<string> SignInWithWindowAsync(CancellationToken cancellationToken = default)
        {
            var line = await _signIn.SignInWithWindowAsync(cancellationToken).ConfigureAwait(false);
            _overlay.Refresh();
            return line;
        }

        /// <summary>The "Sign out" button.</summary>
        public async Task<string> SignOutAsync(CancellationToken cancellationToken = default)
        {
            var line = await _signIn.SignOutAsync(cancellationToken).ConfigureAwait(false);
            _overlay.Refresh();
            return line;
        }

        /// <summary>The Driver's clubs for the pinned-club choice.</summary>
        public Task<RaceNetResult<IReadOnlyList<ClubMembership>>> LoadClubsAsync(CancellationToken cancellationToken = default) =>
            _overlay.Client.GetClubsAsync(cancellationToken);

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _timer?.Dispose();
            _signIn.LineChanged -= OnSignInLine;
            _overlay.Dispose();
            SaveIfChanged();
        }

        /// <summary>Keeps the rally matched last for the next run of SimHub. It changes no setting the tower reads.</summary>
        private void RememberRally(PreviousRally rally)
        {
            lock (_settingsLock)
            {
                var copy = _settings.Clone();
                (copy.LastClubId, copy.LastRallyId) = (rally.ClubId, rally.RallyId);
                _settings = copy;
                _dirty = true;
            }
        }

        private void SaveIfChanged()
        {
            lock (_saveLock)
            {
                PluginSettings settings;
                lock (_settingsLock)
                {
                    if (!_dirty)
                        return;
                    _dirty = false;
                    settings = _settings.Clone();
                }
                try
                {
                    _save(settings);
                }
                catch (Exception e)
                {
                    _log("Saving the settings failed: " + e.Message);
                }
            }
        }

        private void OnSignInLine(string line) => SignInLineChanged?.Invoke(line);

        private void UpdateStatusLine()
        {
            var status = Host.StatusLine.Of(_overlay.Status, _overlay.ServerError, _overlay.ShowTestTower, _towerSettings.TowerOn);
            var line = status.Text;
            var tone = status.Tone;
            lock (_lineLock)
            {
                _statusTone = tone;
                if (line == _statusLine)
                    return;
                _statusLine = line;
                StatusLineChanged?.Invoke(line);
            }
        }
    }
}
