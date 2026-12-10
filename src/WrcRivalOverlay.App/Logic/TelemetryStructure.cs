using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>One channel of a packet, where it sits in the packet's bytes.</summary>
    public sealed class TelemetryChannel
    {
        public TelemetryChannel(string name, string type, int offset)
        {
            Name = name;
            Type = type;
            Offset = offset;
        }

        /// <summary>The channel's id in the game's files, such as <c>stage_progress</c>.</summary>
        public string Name { get; }

        /// <summary>The channel's type as the game's <c>readme\channels.json</c> names it, such as <c>float32</c>.</summary>
        public string Type { get; }

        /// <summary>The channel's first byte, counting from the start of the packet.</summary>
        public int Offset { get; }

        public int Size => SizeOf(Type);

        /// <summary>The size of each type in bytes. A boolean is one byte, as the check on the gaming PC showed.</summary>
        internal static int SizeOf(string type)
        {
            switch (type)
            {
                case "boolean":
                case "uint8":
                    return 1;
                case "uint16":
                    return 2;
                case "fourcc":
                case "float32":
                    return 4;
                case "uint64":
                    return 8;
                default:
                    throw new ArgumentOutOfRangeException(nameof(type), type, "Not a channel type the structure uses.");
            }
        }
    }

    /// <summary>One packet the app asks the game for: the header channels, then its own, with nothing between them.</summary>
    public sealed class TelemetryPacketLayout
    {
        private readonly int _ownChannels;

        internal TelemetryPacketLayout(string id, string fourCc, int frequencyHz, IEnumerable<(string Name, string Type)> header,
            IEnumerable<(string Name, string Type)> own)
        {
            Id = id;
            FourCc = fourCc;
            FrequencyHz = frequencyHz;
            var channels = new List<TelemetryChannel>();
            var offset = 0;
            var headerCount = 0;
            foreach (var (name, type) in header)
            {
                channels.Add(new TelemetryChannel(name, type, offset));
                offset += TelemetryChannel.SizeOf(type);
                headerCount++;
            }
            foreach (var (name, type) in own)
            {
                channels.Add(new TelemetryChannel(name, type, offset));
                offset += TelemetryChannel.SizeOf(type);
            }
            Channels = channels;
            Length = offset;
            _ownChannels = channels.Count - headerCount;
        }

        /// <summary>The packet's id in the game's files, such as <c>session_update</c>.</summary>
        public string Id { get; }

        /// <summary>The code the game puts in <c>packet_4cc</c>, in lower case as the game sends it.</summary>
        public string FourCc { get; }

        /// <summary>The rate the app's entry in the game's <c>config.json</c> asks for: 0 sends once, -1 every frame.</summary>
        public int FrequencyHz { get; }

        /// <summary>Every channel in wire order, the header channels first.</summary>
        public IReadOnlyList<TelemetryChannel> Channels { get; }

        /// <summary>The packet's length in bytes.</summary>
        public int Length { get; }

        /// <summary>The packet's own channels, after the header, as the structure file lists them.</summary>
        public IEnumerable<TelemetryChannel> OwnChannels => Channels.Skip(Channels.Count - _ownChannels);

        /// <summary>The channel with this name. Throws <see cref="KeyNotFoundException"/> when the packet lacks it.</summary>
        public TelemetryChannel Channel(string name) =>
            Channels.FirstOrDefault(c => c.Name == name) ?? throw new KeyNotFoundException($"{Id} has no channel {name}.");
    }

    /// <summary>
    /// The telemetry structure the app asks the game for, named <c>rivaltower</c>. Every packet starts with
    /// <c>packet_4cc</c> and <c>packet_uid</c>, and both packets arrive on one port. The update packet carries what the
    /// plugin reads through SimHub, so Host gets the same samples from both hosts.
    /// </summary>
    public static class TelemetryStructure
    {
        /// <summary>The structure's id. The game loads it from <c>udp\rivaltower.json</c> in its telemetry folder.</summary>
        public const string Id = "rivaltower";

        private static readonly (string Name, string Type)[] Header =
        {
            ("packet_4cc", "fourcc"),
            ("packet_uid", "uint64"),
        };

        /// <summary>Sent once when a stage loads. Its <c>packet_uid</c> marks the session.</summary>
        public static readonly TelemetryPacketLayout SessionStart =
            new TelemetryPacketLayout("session_start", "sess", 0, Header, Array.Empty<(string, string)>());

        /// <summary>Sent every frame while a stage runs.</summary>
        public static readonly TelemetryPacketLayout SessionUpdate = new TelemetryPacketLayout("session_update", "sesu", -1, Header, new[]
        {
            ("game_mode", "uint8"),
            ("stage_shakedown", "boolean"),
            ("route_id", "uint16"),
            ("vehicle_class_id", "uint16"),
            ("stage_current_time", "float32"),
            ("stage_progress", "float32"),
            ("stage_previous_split_time", "float32"),
            ("stage_result_status", "uint8"),
            ("stage_result_time", "float32"),
        });

        /// <summary>Both packets, in the order the structure file lists them.</summary>
        public static readonly IReadOnlyList<TelemetryPacketLayout> Packets = new[] { SessionStart, SessionUpdate };

        /// <summary>
        /// The text of <c>udp\rivaltower.json</c>: two-space indent, <c>\n</c> line ends and a last newline, the same
        /// on every machine. The version numbers are those of the game's own <c>readme\udp\wrc.json</c>.
        /// </summary>
        public static string RenderFile()
        {
            var file = new JObject
            {
                ["versions"] = new JObject { ["schema"] = 1, ["data"] = 3 },
                ["id"] = Id,
                ["header"] = new JObject { ["channels"] = new JArray(Header.Select(c => c.Name)) },
                ["packets"] = new JArray(Packets.Select(p => new JObject
                {
                    ["id"] = p.Id,
                    ["channels"] = new JArray(p.OwnChannels.Select(c => c.Name)),
                })),
            };
            using (var text = new StringWriter(CultureInfo.InvariantCulture))
            {
                text.NewLine = "\n";
                using (var json = new JsonTextWriter(text) { Formatting = Formatting.Indented, Indentation = 2, CloseOutput = false })
                    file.WriteTo(json);
                text.Write("\n");
                return text.ToString();
            }
        }
    }
}
