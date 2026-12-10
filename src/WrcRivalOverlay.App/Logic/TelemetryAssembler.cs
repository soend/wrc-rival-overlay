using WrcRivalOverlay.Core.Telemetry;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>
    /// Turns decoded packets, in the order they arrive, into the samples Host takes. Each sample means what the plugin's
    /// sample means for the same game state: the start packet's <c>packet_uid</c> stands in for the session start id
    /// SimHub gives the plugin, and floats widen to doubles as SimHub's values do. Not thread safe.
    /// </summary>
    public sealed class TelemetryAssembler
    {
        private long? _sessionStartUid;
        private long? _lastUpdateUid;

        /// <summary>
        /// Takes one packet. Returns the sample for an update packet, or null for a start packet and for an update whose
        /// <c>packet_uid</c> repeats the update before it.
        /// </summary>
        public TelemetrySample? Add(DecodedPacket packet)
        {
            // The game sends uint64. The plugin keeps the same bits in a long.
            var uid = unchecked((long)packet.PacketUid);
            if (packet.Kind == PacketKind.SessionStart)
            {
                _sessionStartUid = uid;
                return null;
            }
            if (uid == _lastUpdateUid)
                return null;
            _lastUpdateUid = uid;
            return new TelemetrySample
            {
                SessionStartUid = _sessionStartUid,
                PacketUid = uid,
                GameMode = packet.GameMode,
                Shakedown = packet.StageShakedown,
                RouteId = packet.RouteId,
                VehicleClassId = packet.VehicleClassId,
                StageCurrentTime = Finite(packet.StageCurrentTime),
                StageProgress = Finite(packet.StageProgress),
                StagePreviousSplitTime = Finite(packet.StagePreviousSplitTime),
                StageResultStatus = packet.StageResultStatus,
                StageResultTime = Finite(packet.StageResultTime),
            };
        }

        /// <summary>A float as a double. Not a number and infinity read as 0, as the plugin reads them from SimHub.</summary>
        private static double Finite(float value) => float.IsNaN(value) || float.IsInfinity(value) ? 0 : value;
    }
}
