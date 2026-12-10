using System.IO;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>Where the game keeps its files on this PC.</summary>
    public interface IGameFolders
    {
        /// <summary>
        /// The game's telemetry folder, <c>My Games\WRC\telemetry</c> in the Documents folder Windows names, which may
        /// have moved to OneDrive. The folder need not exist: the game makes it on its first start.
        /// </summary>
        string TelemetryFolder { get; }
    }

    public static class GameFolders
    {
        /// <summary>The game's telemetry folder inside the given Documents folder.</summary>
        public static string TelemetryFolderIn(string documentsFolder) =>
            Path.Combine(documentsFolder, "My Games", "WRC", "telemetry");
    }
}
