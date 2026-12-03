using System;

namespace WrcRivalOverlay.Plugin.Logic
{
    /// <summary>
    /// Counts SimHub's data updates and the new game packets among them, and says so once a minute, so the log shows
    /// the plugin's real update rate on the gaming PC. Called on SimHub's data thread only.
    /// </summary>
    public sealed class UpdateRate
    {
        public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

        private DateTimeOffset? _since;
        private int _updates;
        private int _packets;
        private long? _lastPacket;

        /// <summary>Counts one data update. Returns a log line when a minute has passed since the first counted one.</summary>
        public string? Count(DateTimeOffset now, long? packetUid)
        {
            _since ??= now;
            _updates++;
            if (packetUid != null && packetUid != _lastPacket)
            {
                _packets++;
                _lastPacket = packetUid;
            }
            var elapsed = now - _since.Value;
            if (elapsed < Interval)
                return null;
            var seconds = elapsed.TotalSeconds;
            var line = FormattableString.Invariant(
                $"Data updates: {_updates / seconds:0.0} a second, new EA WRC packets: {_packets / seconds:0.0} a second, over {seconds:0} s.");
            _since = now;
            _updates = 0;
            _packets = 0;
            return line;
        }
    }
}
