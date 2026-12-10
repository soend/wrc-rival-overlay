using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace WrcRivalOverlay.Host
{
    /// <summary>The settings SimHub saved for the plugin, which fill <c>settings.json</c> once.</summary>
    public static class SimHubSettingsFile
    {
        /// <summary>
        /// Reads <c>PluginsData\Common\RivalTowerPlugin.Settings.json</c> under <paramref name="simHubFolder"/>.
        /// Null when the file is missing or is not a JSON settings object.
        /// </summary>
        public static PluginSettings? Read(string simHubFolder)
        {
            var path = Path.Combine(simHubFolder, "PluginsData", "Common", "RivalTowerPlugin.Settings.json");
            try
            {
                return File.Exists(path) ? SharedSettingsFile.Parse(File.ReadAllText(path, Encoding.UTF8)) : null;
            }
            catch (Exception e) when (e is JsonException || e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
