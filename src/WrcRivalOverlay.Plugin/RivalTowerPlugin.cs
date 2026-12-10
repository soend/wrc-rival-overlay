using System;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using GameReaderCommon;
using SimHub.Plugins;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Plugin.Logic;
using WrcRivalOverlay.Web;
using WrcRivalOverlay.Windows;

namespace WrcRivalOverlay.Plugin
{
    /// <summary>
    /// The SimHub side of the plugin, kept thin: it hands SimHub's data to <see cref="TowerCharge"/>, which runs the
    /// tower through an <see cref="OverlayHost"/> while the WRC rival tower app is not running, and is tested on Linux.
    /// This class and the settings screen get their first real run on the gaming PC.
    /// </summary>
    [PluginDescription("Shows the stage and rally gaps to RaceNet club rivals in a Streamlabs browser source.")]
    [PluginAuthor("soend")]
    [PluginName("WRC rival tower")]
    [SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
        Justification = "SimHub ends a plugin by calling End, which disposes the tower charge. SimHub never calls Dispose.")]
    public sealed class RivalTowerPlugin : IPlugin, IDataPlugin, IWPFSettingsV2
    {
        public const string SettingsName = "Settings";

        /// <summary>Shown in SimHub's controls and events as <c>RivalTowerPlugin.ToggleRivalTower</c>.</summary>
        public const string ToggleActionName = "ToggleRivalTower";

        // SimHub rebuilds every plugin when the game changes. These live for the whole run of SimHub, so the sign-in,
        // with its renewal schedule, the account name and the one WebView2 environment, survives that.
        private static readonly PluginPaths Paths = new PluginPaths(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        // Neither client follows redirects. A redirect would carry the refresh cookie, set by hand on the renewal, to
        // whatever host RaceNet's answer named. A 3xx comes back as an answer RaceNet should not have given.
        private static readonly HttpRaceNetTransport RaceNet = new HttpRaceNetTransport(
            new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) });
        private static readonly SignInSession SignIn = new SignInSession(
            new RaceNetTokenProvider(
                new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) },
                SystemClock.Instance),
            RaceNet, SystemClock.Instance, Log,
            new TokenStore(Paths.SignInFile, new DpapiProtector()),
            new WebViewSignInBrowser(Paths.BrowserProfileFolder, Log),
            (title, text) => WindowsNotification.Show(title, text, Log));
        // One file object for every plugin object, so its lock also covers a save from the last one in End.
        private static readonly SharedSettingsFile SettingsFile = new SharedSettingsFile(Paths.SettingsFile, Log);
        private static readonly WindowsAppSignal AppSignal = new WindowsAppSignal();

        // Static, so it lasts the whole run of SimHub. A club pinned in an earlier run is forgotten once, when SimHub
        // starts, and not again each time a game change makes a new plugin object.
        private static readonly RunStart SimHubStart = new RunStart();
        private static readonly UpdateChecker Updates = new UpdateChecker(
            BuildVersion.ReleaseOf(typeof(RivalTowerPlugin).Assembly),
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
            Paths.UpdateNotifiedFile,
            release => WindowsNotification.Show(UpdateChecker.NoticeTitle(release), UpdateChecker.NoticeText,
                Log, () => WindowsNotification.OpenPage(release.Page, Log), info: true),
            Log);

        private readonly UpdateRate _rate = new UpdateRate();
        private TowerCharge? _charge;
        private TowerPreview? _preview;
        private bool _dataUpdateFailed;

        public PluginManager PluginManager { get; set; } = null!;

        public ImageSource PictureIcon => PluginIcon.Image;

        public string LeftMenuTitle => "WRC rival tower";

        public void Init(PluginManager pluginManager)
        {
            CaptureBridge.EnsureStarted(Paths.DataFolder, Log);
            var version = BuildVersion.Of(typeof(RivalTowerPlugin).Assembly);
            Log($"Starting, version {version}.");
            var splits = new SplitsCache(Paths.SplitsFolder);
            // SimHub's copy of the settings fills settings.json once, when there is none. It is never written again.
            var charge = new TowerCharge(AppSignal, SettingsFile,
                () => this.ReadCommonSettings<PluginSettings>(SettingsName, () => new PluginSettings()),
                SignIn, RaceNet, SystemClock.Instance, port => new HttpListenerOverlayListener(port), Log,
                splits, Paths.RaceNetSavesFolder, runStart: SimHubStart);
            _charge = charge;
            _preview = new TowerPreview(charge, Paths.PreviewProfileFolder, Log);
            charge.StandingDown += OnStandingDown;
            // Decides at once whether the app has the tower. A failure is logged inside, so nothing waits for it.
            _ = charge.StartAsync();
            Updates.Start();
            // Does nothing while the app runs the tower.
            this.AddAction(ToggleActionName, (manager, action) => _charge?.ToggleTower());
        }

        public void DataUpdate(PluginManager pluginManager, ref GameData data)
        {
            var charge = _charge;
            if (charge == null || !charge.InCharge || !data.GameRunning)
                return;
            try
            {
                var sample = TelemetryReader.Read(name => pluginManager.GetPropertyValue(name));
                var line = _rate.Count(DateTimeOffset.UtcNow, sample?.PacketUid);
                if (line != null)
                    Log(line);
                if (sample != null)
                    charge.Push(sample);
            }
            catch (Exception e)
            {
                // This runs about 60 times a second. One log entry is enough.
                if (!_dataUpdateFailed)
                    Log("Reading telemetry failed: " + e);
                _dataUpdateFailed = true;
            }
        }

        public void End(PluginManager pluginManager)
        {
            var charge = _charge;
            _charge = null;
            if (charge == null)
                return;
            charge.StandingDown -= OnStandingDown;
            _preview?.Close();
            _preview = null;
            charge.Dispose();
            Log("Stopped.");
        }

        public System.Windows.Controls.Control GetWPFSettingsControl(PluginManager pluginManager) =>
            new SettingsControl(_charge!, SignIn, Updates, BuildVersion.Line(typeof(RivalTowerPlugin).Assembly),
                nameof(RivalTowerPlugin) + "." + ToggleActionName, _preview!.Open);

        /// <summary>
        /// The app took the tower: the preview closes. The sign-in session has already closed any sign-in window or
        /// silent renewal. Comes from a timer thread, so the window work goes to SimHub's UI thread.
        /// </summary>
        private void OnStandingDown()
        {
            var preview = _preview;
            if (preview != null)
                Application.Current?.Dispatcher.BeginInvoke(new Action(preview.Close));
        }

        private static void Log(string line) => SimHub.Logging.Current.Info("WRC rival tower: " + line);
    }
}
