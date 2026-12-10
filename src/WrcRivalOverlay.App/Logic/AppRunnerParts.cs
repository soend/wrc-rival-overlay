using System;
using System.Net.Http;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Web;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>Finds the folder SimHub is installed in, as <c>tools/install-from-source.ps1</c> does.</summary>
    public interface ISimHubFinder
    {
        /// <summary>SimHub's folder, or null when SimHub is not installed or cannot be found.</summary>
        string? FindFolder();
    }

    /// <summary>Opens the app's telemetry port. <see cref="TelemetryListener.TryOpen"/> outside the tests.</summary>
    /// <returns>What closes the port, or null with the reason in <paramref name="error"/>.</returns>
    public delegate IDisposable? TelemetryOpener(int port, Action<byte[]> received, out string? error);

    /// <summary>
    /// What <see cref="AppRunner"/> is made from. The constructor takes what has no stand-in; the properties have
    /// defaults for the app and are replaced in tests.
    /// </summary>
    public sealed class AppRunnerParts
    {
        /// <param name="paths">Where both hosts keep their files.</param>
        /// <param name="raceNet">RaceNet for the tower's calls.</param>
        /// <param name="tokens">The RaceNet tokens the sign-in session renews.</param>
        /// <param name="protector">Encrypts <c>signin.dat</c>, DPAPI in the app.</param>
        /// <param name="log">One line for the app's log, a <see cref="DailyLog"/> in the app.</param>
        public AppRunnerParts(PluginPaths paths, IRaceNetTransport raceNet, RaceNetTokenProvider tokens, ITokenProtector protector,
            IGameFolders gameFolders, IProcessCheck processes, ISimHubFinder simHub, IAppNotifier notifier, Action<string> log)
        {
            Paths = paths;
            RaceNet = raceNet;
            Tokens = tokens;
            Protector = protector;
            GameFolders = gameFolders;
            Processes = processes;
            SimHub = simHub;
            Notifier = notifier;
            Log = log;
        }

        public PluginPaths Paths { get; }

        public IRaceNetTransport RaceNet { get; }

        public RaceNetTokenProvider Tokens { get; }

        public ITokenProtector Protector { get; }

        public IGameFolders GameFolders { get; }

        public IProcessCheck Processes { get; }

        public ISimHubFinder SimHub { get; }

        public IAppNotifier Notifier { get; }

        public Action<string> Log { get; }

        /// <summary>The sign-in window, the app's WebView2 adapter. Without one nobody can sign in.</summary>
        public ISignInBrowser? SignInBrowser { get; set; }

        /// <summary>The version line for the log, such as <c>v1.3.0 (abc1234)</c>.</summary>
        public string VersionLine { get; set; } = "unknown";

        /// <summary>The release tag the app was built for, or null for a build from source, which never checks for updates.</summary>
        public string? ReleaseVersion { get; set; }

        /// <summary>For the update check. A new client with a 30 second timeout if null.</summary>
        public HttpClient? UpdateHttp { get; set; }

        public IClock Clock { get; set; } = SystemClock.Instance;

        /// <summary>The local time, which names the log's and the telemetry saves' files.</summary>
        public Func<DateTime> LocalNow { get; set; } = () => DateTime.Now;

        /// <summary>Opens a web port. Throws when another program holds it.</summary>
        public Func<int, IOverlayListener> Listen { get; set; } = port => new HttpListenerOverlayListener(port);

        public TelemetryOpener OpenTelemetry { get; set; } = (int port, Action<byte[]> received, out string? error) =>
            TelemetryListener.TryOpen(port, received, out error);

        /// <summary>Starts a repeating callback and returns what stops it. A thread pool timer if null.</summary>
        public Func<TimeSpan, Func<Task>, IDisposable>? StartTimer { get; set; }
    }
}
