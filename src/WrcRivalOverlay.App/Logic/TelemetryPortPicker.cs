using System;
using System.Collections.Generic;
using System.Linq;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>
    /// Picks the port the app asks the game to send to. There is no setting for it: the app starts at 20888, clear of
    /// the game's own 20777 and of every entry found on the gaming PC, and goes up one at a time.
    /// </summary>
    public sealed class TelemetryPortPicker
    {
        public const int FirstPort = 20888;

        private readonly Func<int, bool> _canOpen;

        /// <param name="canOpen">True when the app can open this UDP port on <c>127.0.0.1</c> now.</param>
        public TelemetryPortPicker(Func<int, bool> canOpen) => _canOpen = canOpen;

        /// <summary>
        /// The first port from 20888 up that no other entry in <c>config.json</c> names and that can be opened. Throws
        /// <see cref="InvalidOperationException"/> when none up to 65535 is.
        /// </summary>
        /// <param name="otherEntryPorts">The ports of every entry that is not the app's, switched on or not.</param>
        public int Pick(IEnumerable<int> otherEntryPorts)
        {
            var taken = new HashSet<int>(otherEntryPorts);
            for (var port = FirstPort; port <= 65535; port++)
            {
                if (!taken.Contains(port) && _canOpen(port))
                    return port;
            }
            throw new InvalidOperationException($"No port from {FirstPort} to 65535 is free.");
        }
    }
}
