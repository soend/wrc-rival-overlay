using System.IO;

namespace WrcRivalOverlay.Host
{
    /// <summary>
    /// Where both hosts keep their state: one folder under the Windows user's local application data, never the SimHub
    /// folder and never the repo.
    /// </summary>
    public sealed class PluginPaths
    {
        /// <param name="localAppData">%LOCALAPPDATA% in the hosts, a temporary folder in tests.</param>
        public PluginPaths(string localAppData)
        {
            DataFolder = Path.Combine(localAppData, "WrcRivalOverlay");
        }

        /// <summary>%LOCALAPPDATA%\WrcRivalOverlay.</summary>
        public string DataFolder { get; }

        /// <summary>Splits kept until the rally closes.</summary>
        public string SplitsFolder => Path.Combine(DataFolder, "splits");

        /// <summary>RaceNet answers saved while "Save RaceNet data" is on, one folder per run of SimHub.</summary>
        public string RaceNetSavesFolder => Path.Combine(DataFolder, "racenet-saves");

        /// <summary>The encrypted refresh token.</summary>
        public string SignInFile => Path.Combine(DataFolder, "signin.dat");

        /// <summary>The sign-in window's own browser profile, cookies included.</summary>
        public string BrowserProfileFolder => Path.Combine(DataFolder, "browser");

        /// <summary>The appearance preview's browser profile, kept apart from the sign-in window's.</summary>
        public string PreviewProfileFolder => Path.Combine(DataFolder, "preview");

        /// <summary>The release tag the update check notified last.</summary>
        public string UpdateNotifiedFile => Path.Combine(DataFolder, "update-notified.txt");

        /// <summary>The settings both hosts share.</summary>
        public string SettingsFile => Path.Combine(DataFolder, "settings.json");

        /// <summary>The settings only the app has, such as its window's size and place.</summary>
        public string AppSettingsFile => Path.Combine(DataFolder, "app.json");

        /// <summary>The app's preview browser profile, apart from the plugin's so the two never share one.</summary>
        public string AppPreviewProfileFolder => Path.Combine(DataFolder, "app-preview");

        /// <summary>
        /// The DLLs the app's exe carries, unpacked into one folder per build. The app's <c>Program.Main</c> spells
        /// this path out itself, because it needs the folder before this class can load.
        /// </summary>
        public string LibrariesFolder => Path.Combine(DataFolder, "lib");

        /// <summary>The app's log files.</summary>
        public string LogsFolder => Path.Combine(DataFolder, "logs");

        /// <summary>Telemetry the app saved while "Save telemetry" is on, one file per run of the app.</summary>
        public string TelemetrySavesFolder => Path.Combine(DataFolder, "telemetry-saves");
    }
}
