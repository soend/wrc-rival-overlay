using System;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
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
    /// The SimHub side of the plugin, kept thin: it hands SimHub's data to <see cref="OverlayHost"/>, which does the
    /// work and is tested on Linux. This class and the settings screen get their first real run on the gaming PC.
    /// </summary>
    [PluginDescription("Shows the stage and rally gaps to RaceNet club rivals in a Streamlabs browser source.")]
    [PluginAuthor("soend")]
    [PluginName("WRC rival tower")]
    [SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
        Justification = "SimHub ends a plugin by calling End, which disposes the host. SimHub never calls Dispose.")]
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
        private static readonly UpdateChecker Updates = new UpdateChecker(
            BuildVersion.ReleaseOf(typeof(RivalTowerPlugin).Assembly),
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
            Paths.UpdateNotifiedFile,
            release => WindowsNotification.Show(
                $"WRC rival tower {release.Tag} is out",
                "Click here for the download page. Your settings and RaceNet sign-in are kept when you update.",
                Log, () => WindowsNotification.OpenPage(release.Page, Log), info: true),
            Log);

        private readonly UpdateRate _rate = new UpdateRate();
        private OverlayHost? _host;
        private TowerPreview? _preview;
        private bool _dataUpdateFailed;

        public PluginManager PluginManager { get; set; } = null!;

        public ImageSource PictureIcon => PluginIcon.Image;

        public string LeftMenuTitle => "WRC rival tower";

        public void Init(PluginManager pluginManager)
        {
            var version = BuildVersion.Of(typeof(RivalTowerPlugin).Assembly);
            Log($"Starting, version {version}.");
            var settings = this.ReadCommonSettings<PluginSettings>(SettingsName, () => new PluginSettings());
            var splits = new SplitsCache(Paths.SplitsFolder);
            _host = new OverlayHost(settings ?? new PluginSettings(), RaceNet, SignIn,
                SystemClock.Instance, port => new HttpListenerOverlayListener(port),
                saved => this.SaveCommonSettings(SettingsName, saved), Log, splits, Paths.RaceNetSavesFolder);
            _host.Start();
            Updates.Start();
            _preview = new TowerPreview(_host, Paths.PreviewProfileFolder, Log);
            this.AddAction(ToggleActionName, (manager, action) => _host?.ToggleTower());
        }

        public void DataUpdate(PluginManager pluginManager, ref GameData data)
        {
            var host = _host;
            if (host == null || !data.GameRunning)
                return;
            try
            {
                var sample = TelemetryReader.Read(name => pluginManager.GetPropertyValue(name));
                var line = _rate.Count(DateTimeOffset.UtcNow, sample?.PacketUid);
                if (line != null)
                    Log(line);
                if (sample != null)
                    host.Push(sample);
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
            var host = _host;
            _host = null;
            if (host == null)
                return;
            _preview?.Close();
            _preview = null;
            host.Dispose();
            Log("Stopped.");
        }

        public System.Windows.Controls.Control GetWPFSettingsControl(PluginManager pluginManager) =>
            new SettingsControl(_host!, Updates, BuildVersion.Line(typeof(RivalTowerPlugin).Assembly),
                nameof(RivalTowerPlugin) + "." + ToggleActionName, _preview!.Open);

        private static void Log(string line) => SimHub.Logging.Current.Info("WRC rival tower: " + line);
    }
}
