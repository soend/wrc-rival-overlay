using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>
    /// The settings only the app has, kept in <c>app.json</c> next to the shared <c>settings.json</c>. The telemetry
    /// port is not here: the game's <c>config.json</c> holds it.
    /// </summary>
    public sealed class AppSettings
    {
        private Dictionary<string, JToken?> _unknownKeys = new Dictionary<string, JToken?>();

        /// <summary>Keys a newer app wrote. They are kept as they were and saved again.</summary>
        [JsonExtensionData]
        public IDictionary<string, JToken?> UnknownKeys => _unknownKeys;

        /// <summary>The window's place and size when it was last normal, in WPF's units. Null until it has been saved.</summary>
        public double? WindowLeft { get; set; }

        public double? WindowTop { get; set; }

        public double? WindowWidth { get; set; }

        public double? WindowHeight { get; set; }

        public bool WindowMaximized { get; set; }

        /// <summary>When the app last changed its entries in the game's <c>config.json</c>, or null if it never did.</summary>
        public DateTime? LastConfigChangeUtc { get; set; }

        /// <summary>Whether the notification that the app keeps running in the tray has been shown. It is shown once.</summary>
        public bool TrayNoticeShown { get; set; }

        /// <summary>"Save telemetry": every packet the game sends goes into a file, for making test data.</summary>
        public bool SaveTelemetry { get; set; }

        /// <summary>
        /// What the switch in the title bar chose: <see cref="ThemeChoice.Light"/> or <see cref="ThemeChoice.Dark"/>.
        /// Null, or anything else, follows Windows.
        /// </summary>
        public string? Theme { get; set; }

        /// <summary>A copy that shares nothing with this one, unknown keys included.</summary>
        public AppSettings Clone()
        {
            var copy = (AppSettings)MemberwiseClone();
            copy._unknownKeys = _unknownKeys.ToDictionary(pair => pair.Key, pair => pair.Value?.DeepClone());
            return copy;
        }
    }

    /// <summary><c>app.json</c>. Written through a temporary file and a swap, as <c>settings.json</c> is.</summary>
    public sealed class AppSettingsFile
    {
        private readonly Action<string> _log;
        private readonly object _lock = new object();

        /// <param name="log">One line for the app's log.</param>
        public AppSettingsFile(string path, Action<string> log)
        {
            FilePath = path;
            _log = log;
        }

        public string FilePath { get; }

        /// <summary>The saved settings. A missing file gives the defaults, and so does a damaged one, with a log line.</summary>
        public AppSettings Load()
        {
            lock (_lock)
            {
                if (!File.Exists(FilePath))
                    return new AppSettings();
                string problem;
                try
                {
                    var settings = JsonConvert.DeserializeObject<AppSettings>(File.ReadAllText(FilePath, Encoding.UTF8));
                    if (settings != null)
                        return settings;
                    problem = "it holds no settings";
                }
                catch (Exception e) when (e is JsonException || e is IOException || e is UnauthorizedAccessException)
                {
                    problem = e.GetType().Name + ": " + e.Message;
                }
                _log("app.json could not be read (" + problem + "). Using the defaults until a setting changes.");
                return new AppSettings();
            }
        }

        /// <summary>Replaces the file. It is written next to the old one and then swapped in.</summary>
        public void Save(AppSettings settings)
        {
            var json = JsonConvert.SerializeObject(settings, Formatting.Indented);
            lock (_lock)
            {
                var folder = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(folder))
                    Directory.CreateDirectory(folder);
                var temp = FilePath + ".new";
                File.WriteAllText(temp, json, new UTF8Encoding(false));
                if (File.Exists(FilePath))
                    File.Replace(temp, FilePath, null);
                else
                    File.Move(temp, FilePath);
            }
        }
    }
}
