using System;
using System.Globalization;
using WrcRivalOverlay.Core.Telemetry;

namespace WrcRivalOverlay.Plugin.Logic
{
    /// <summary>
    /// Copies the spec's channels out of SimHub's raw EA Sports WRC data into a <see cref="TelemetrySample"/>. SimHub
    /// keeps the last packet of each type under <c>DataCorePlugin.GameRawData</c>, and the packet ids sit in each
    /// packet's <c>header</c>, as in the recordings.
    /// </summary>
    public static class TelemetryReader
    {
        public const string Update = "DataCorePlugin.GameRawData.SessionUpdate.";
        public const string Start = "DataCorePlugin.GameRawData.SessionStart.";

        public const string PacketUid = Update + "header.packet_uid";
        public const string SessionStartUid = Start + "header.packet_uid";
        public const string GameMode = Update + "game_mode";
        public const string Shakedown = Update + "stage_shakedown";
        public const string RouteId = Update + "route_id";
        public const string VehicleClassId = Update + "vehicle_class_id";
        public const string StageCurrentTime = Update + "stage_current_time";
        public const string StageProgress = Update + "stage_progress";
        public const string StagePreviousSplitTime = Update + "stage_previous_split_time";
        public const string StageResultStatus = Update + "stage_result_status";
        public const string StageResultTime = Update + "stage_result_time";

        /// <summary>
        /// Reads one sample through <paramref name="property"/>, which is SimHub's <c>GetPropertyValue</c> in the
        /// plugin. Returns null when there is no <c>SessionUpdate</c> packet id, which means another game or no data yet.
        /// </summary>
        public static TelemetrySample? Read(Func<string, object?> property)
        {
            var packet = Id(property(PacketUid));
            if (packet == null)
                return null;
            return new TelemetrySample
            {
                PacketUid = packet.Value,
                SessionStartUid = Id(property(SessionStartUid)),
                GameMode = (int)Number(property(GameMode)),
                Shakedown = Number(property(Shakedown)) != 0,
                RouteId = (int)Number(property(RouteId)),
                VehicleClassId = (int)Number(property(VehicleClassId)),
                StageCurrentTime = Number(property(StageCurrentTime)),
                StageProgress = Number(property(StageProgress)),
                StagePreviousSplitTime = Number(property(StagePreviousSplitTime)),
                StageResultStatus = (int)Number(property(StageResultStatus)),
                StageResultTime = Number(property(StageResultTime)),
            };
        }

        /// <summary>Any number SimHub hands back, a bool, or numeric text. Anything else reads as 0, as a blank does in a recording.</summary>
        internal static double Number(object? value)
        {
            switch (value)
            {
                case null: return 0;
                case bool b: return b ? 1 : 0;
                case string text:
                    return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
                case IConvertible convertible:
                    try
                    {
                        var number = convertible.ToDouble(CultureInfo.InvariantCulture);
                        return double.IsNaN(number) || double.IsInfinity(number) ? 0 : number;
                    }
                    catch (Exception e) when (e is FormatException || e is InvalidCastException || e is OverflowException)
                    {
                        return 0;
                    }
                default: return 0;
            }
        }

        /// <summary>A packet id. The game sends uint64, which fits a long for any id a session reaches.</summary>
        internal static long? Id(object? value)
        {
            switch (value)
            {
                case null: return null;
                case ulong u: return unchecked((long)u);
                case long l: return l;
                case string text:
                    return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : (long?)null;
                case bool _: return null;
                case IConvertible _:
                    var number = Number(value);
                    return number >= long.MinValue && number <= long.MaxValue ? (long)number : (long?)null;
                default: return null;
            }
        }
    }
}
