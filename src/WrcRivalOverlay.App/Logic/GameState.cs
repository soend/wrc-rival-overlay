using System;
using System.IO;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>Whether a program runs, asked by its name and without opening it.</summary>
    public interface IProcessCheck
    {
        /// <summary>True when a process with this name runs, the name being the program's file name without <c>.exe</c>.</summary>
        bool IsRunning(string processName);
    }

    /// <summary>The result of <see cref="GameState.Check"/>.</summary>
    public sealed class GameStatus
    {
        public GameStatus(bool isGameRunning, DateTime? logTimeUtc, bool restartNeeded)
        {
            IsGameRunning = isGameRunning;
            LogTimeUtc = logTimeUtc;
            RestartNeeded = restartNeeded;
        }

        public bool IsGameRunning { get; }

        /// <summary>When the game last wrote <c>log.txt</c>, taken as its start. Null when there is no log yet.</summary>
        public DateTime? LogTimeUtc { get; }

        /// <summary>The game runs with a config from before the app's last change, so it has to start again.</summary>
        public bool RestartNeeded { get; }
    }

    /// <summary>
    /// Whether the game runs, and whether it read the app's entries. The game reads <c>config.json</c> only when it
    /// starts, and rewrites <c>log.txt</c> in its telemetry folder each time, so that file's time stands for its start.
    /// </summary>
    public sealed class GameState
    {
        /// <summary>The game's program name, <c>WRC.exe</c>, without <c>.exe</c>.</summary>
        public const string ProcessName = "WRC";

        private readonly IGameFolders _folders;
        private readonly IProcessCheck _processes;
        private bool _packetSinceChange;

        /// <param name="lastChangeUtc">When the app last changed its entries, from its settings, or null if it never did.</param>
        public GameState(IGameFolders folders, IProcessCheck processes, DateTime? lastChangeUtc)
        {
            _folders = folders;
            _processes = processes;
            LastChangeUtc = lastChangeUtc;
        }

        /// <summary>When the app last changed its entries. The app keeps it in its settings.</summary>
        public DateTime? LastChangeUtc { get; private set; }

        /// <summary>The app switched telemetry on or moved its port at this time.</summary>
        public void NoteChange(DateTime utc)
        {
            LastChangeUtc = utc;
            _packetSinceChange = false;
        }

        /// <summary>A valid packet arrived, so the game reads the app's entries and needs no restart.</summary>
        public void NotePacket() => _packetSinceChange = true;

        /// <summary>
        /// Looks at the game now. A restart is needed when the game runs and the app changed its entries after
        /// <c>log.txt</c>'s time, or there is no <c>log.txt</c> yet, and no valid packet came since the change.
        /// </summary>
        public GameStatus Check()
        {
            var running = _processes.IsRunning(ProcessName);
            var logTime = LogTime();
            var restart = running && LastChangeUtc != null && !_packetSinceChange && (logTime == null || LastChangeUtc > logTime);
            return new GameStatus(running, logTime, restart);
        }

        private DateTime? LogTime()
        {
            var path = Path.Combine(_folders.TelemetryFolder, "log.txt");
            try
            {
                return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : (DateTime?)null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
