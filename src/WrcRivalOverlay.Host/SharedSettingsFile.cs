using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace WrcRivalOverlay.Host
{
    /// <summary>
    /// <c>settings.json</c>, the settings both hosts share: one flat JSON object with the fields of
    /// <see cref="PluginSettings"/>, and any keys a newer host wrote. Only the host in charge writes it.
    /// </summary>
    public sealed class SharedSettingsFile
    {
        private readonly Action<string> _log;
        private readonly object _lock = new object();

        /// <param name="log">One line for the host's log.</param>
        public SharedSettingsFile(string path, Action<string> log)
        {
            FilePath = path;
            _log = log;
        }

        public string FilePath { get; }

        /// <summary>
        /// The saved settings. A missing file gives the defaults. A file that does not read gives the defaults and a
        /// log line, and stays as it is until a setting changes and is saved over it.
        /// </summary>
        public PluginSettings Load()
        {
            lock (_lock)
            {
                if (!File.Exists(FilePath))
                    return new PluginSettings();
                string? problem;
                try
                {
                    var settings = Parse(File.ReadAllText(FilePath, Encoding.UTF8));
                    if (settings != null)
                        return settings;
                    problem = "it holds no settings";
                }
                catch (Exception e) when (e is JsonException || e is IOException || e is UnauthorizedAccessException)
                {
                    problem = e.GetType().Name + ": " + e.Message;
                }
                _log("settings.json could not be read (" + problem + "). Using the defaults until a setting changes.");
                return new PluginSettings();
            }
        }

        /// <summary>
        /// The saved settings, making the file first when there is none. It is filled from <paramref name="firstFill"/>,
        /// or from the defaults when that returns null. Once the file exists, <paramref name="firstFill"/> is never
        /// called again.
        /// </summary>
        /// <param name="firstFill">The settings SimHub saved for the plugin, or null when there are none.</param>
        public PluginSettings LoadOrCreate(Func<PluginSettings?> firstFill)
        {
            lock (_lock)
            {
                if (File.Exists(FilePath))
                    return Load();
                var settings = firstFill() ?? new PluginSettings();
                Save(settings);
                _log("Made settings.json.");
                return settings;
            }
        }

        /// <summary>Replaces the file. It is written next to the old one and then swapped in.</summary>
        public void Save(PluginSettings settings)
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

        /// <summary>Reads one flat settings object. Null for a file that holds <c>null</c> or nothing.</summary>
        internal static PluginSettings? Parse(string json) => JsonConvert.DeserializeObject<PluginSettings>(json);
    }
}
