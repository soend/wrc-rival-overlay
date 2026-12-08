using System;
using System.Globalization;
using System.Text;

namespace WrcRivalOverlay.App.Logic
{
    public enum PacketKind
    {
        SessionStart,
        SessionUpdate,
    }

    /// <summary>Why a packet was ignored. The app logs each kind once.</summary>
    public enum PacketRejection
    {
        /// <summary>The packet's code is neither <c>sess</c> nor <c>sesu</c>.</summary>
        UnknownCode,
        /// <summary>The packet is not as long as its code says, or too short to hold a code.</summary>
        WrongLength,
    }

    /// <summary>
    /// One packet as the game sent it, with each channel in its wire type. A start packet holds only its
    /// <see cref="PacketUid"/>, and its other values stay zero.
    /// </summary>
    public sealed class DecodedPacket
    {
        public PacketKind Kind { get; set; }

        public ulong PacketUid { get; set; }

        public byte GameMode { get; set; }

        public bool StageShakedown { get; set; }

        public ushort RouteId { get; set; }

        public ushort VehicleClassId { get; set; }

        public float StageCurrentTime { get; set; }

        public float StageProgress { get; set; }

        public float StagePreviousSplitTime { get; set; }

        public byte StageResultStatus { get; set; }

        public float StageResultTime { get; set; }
    }

    /// <summary>A decoded packet, or why there is none.</summary>
    public sealed class PacketDecodeResult
    {
        private PacketDecodeResult(DecodedPacket? packet, PacketRejection? rejection, string reason)
        {
            Packet = packet;
            Rejection = rejection;
            Reason = reason;
        }

        /// <summary>Null when the packet was rejected.</summary>
        public DecodedPacket? Packet { get; }

        /// <summary>Null when the packet was decoded.</summary>
        public PacketRejection? Rejection { get; }

        /// <summary>What was wrong, for the log. Empty when the packet was decoded.</summary>
        public string Reason { get; }

        internal static PacketDecodeResult Decoded(DecodedPacket packet) => new PacketDecodeResult(packet, null, "");

        internal static PacketDecodeResult Rejected(PacketRejection rejection, string reason) => new PacketDecodeResult(null, rejection, reason);
    }

    /// <summary>
    /// Turns the bytes of one datagram into a <see cref="DecodedPacket"/>, by the layout in
    /// <see cref="TelemetryStructure"/>. Values are little endian, as the game sends them and as every PC the app runs on
    /// stores them.
    /// </summary>
    public static class PacketDecoder
    {
        private static readonly TelemetryPacketLayout Update = TelemetryStructure.SessionUpdate;
        private static readonly int PacketUid = Update.Channel("packet_uid").Offset;
        private static readonly int GameMode = Update.Channel("game_mode").Offset;
        private static readonly int Shakedown = Update.Channel("stage_shakedown").Offset;
        private static readonly int RouteId = Update.Channel("route_id").Offset;
        private static readonly int VehicleClassId = Update.Channel("vehicle_class_id").Offset;
        private static readonly int StageCurrentTime = Update.Channel("stage_current_time").Offset;
        private static readonly int StageProgress = Update.Channel("stage_progress").Offset;
        private static readonly int StagePreviousSplitTime = Update.Channel("stage_previous_split_time").Offset;
        private static readonly int StageResultStatus = Update.Channel("stage_result_status").Offset;
        private static readonly int StageResultTime = Update.Channel("stage_result_time").Offset;

        /// <summary>
        /// Decodes one datagram. The code counts in either case: the game sends <c>sess</c> and <c>sesu</c>, and its
        /// own reference file lists them in capitals.
        /// </summary>
        public static PacketDecodeResult Decode(byte[] datagram)
        {
            if (datagram.Length < 4)
                return PacketDecodeResult.Rejected(PacketRejection.WrongLength, $"A packet of {datagram.Length} bytes is too short to hold a code.");
            var code = Encoding.ASCII.GetString(datagram, 0, 4);
            TelemetryPacketLayout layout;
            PacketKind kind;
            if (string.Equals(code, TelemetryStructure.SessionUpdate.FourCc, StringComparison.OrdinalIgnoreCase))
            {
                layout = TelemetryStructure.SessionUpdate;
                kind = PacketKind.SessionUpdate;
            }
            else if (string.Equals(code, TelemetryStructure.SessionStart.FourCc, StringComparison.OrdinalIgnoreCase))
            {
                layout = TelemetryStructure.SessionStart;
                kind = PacketKind.SessionStart;
            }
            else
            {
                return PacketDecodeResult.Rejected(PacketRejection.UnknownCode, $"A packet came with the unknown code '{Printable(datagram)}'.");
            }
            if (datagram.Length != layout.Length)
            {
                return PacketDecodeResult.Rejected(PacketRejection.WrongLength,
                    $"A '{code}' packet came with {datagram.Length} bytes, not {layout.Length}.");
            }

            var packet = new DecodedPacket { Kind = kind, PacketUid = BitConverter.ToUInt64(datagram, PacketUid) };
            if (kind == PacketKind.SessionUpdate)
            {
                packet.GameMode = datagram[GameMode];
                packet.StageShakedown = datagram[Shakedown] != 0;
                packet.RouteId = BitConverter.ToUInt16(datagram, RouteId);
                packet.VehicleClassId = BitConverter.ToUInt16(datagram, VehicleClassId);
                packet.StageCurrentTime = BitConverter.ToSingle(datagram, StageCurrentTime);
                packet.StageProgress = BitConverter.ToSingle(datagram, StageProgress);
                packet.StagePreviousSplitTime = BitConverter.ToSingle(datagram, StagePreviousSplitTime);
                packet.StageResultStatus = datagram[StageResultStatus];
                packet.StageResultTime = BitConverter.ToSingle(datagram, StageResultTime);
            }
            return PacketDecodeResult.Decoded(packet);
        }

        /// <summary>The code as text when it is four printable characters, or else its bytes in hex.</summary>
        private static string Printable(byte[] datagram)
        {
            var text = new StringBuilder(8);
            for (var i = 0; i < 4; i++)
            {
                if (datagram[i] < 0x20 || datagram[i] > 0x7e)
                {
                    text.Clear();
                    for (var j = 0; j < 4; j++)
                        text.Append(datagram[j].ToString("x2", CultureInfo.InvariantCulture));
                    return text.ToString();
                }
                text.Append((char)datagram[i]);
            }
            return text.ToString();
        }
    }
}
