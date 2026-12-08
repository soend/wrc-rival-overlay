using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>What the game's telemetry folder says about the app's telemetry, from the worst case down.</summary>
    public enum GameTelemetryState
    {
        /// <summary>The telemetry folder or its <c>config.json</c> is not there. The game makes both on its first start.</summary>
        FolderMissing,

        /// <summary><c>config.json</c> cannot be read as JSON or has no <c>udp.packets</c> list. The app changes nothing.</summary>
        ConfigDamaged,

        /// <summary>The app's entries are missing, switched off or wrong, or the structure file does not match this version.</summary>
        NotSwitchedOn,

        /// <summary>Everything is in place, but another enabled entry sends to the app's port.</summary>
        PortTaken,

        /// <summary>Both entries and the structure file are as this version of the app wants them.</summary>
        InPlace,
    }

    /// <summary>The result of <see cref="GameTelemetryConfig.Check"/>.</summary>
    public sealed class GameTelemetryStatus
    {
        public GameTelemetryStatus(GameTelemetryState state, int? port, IReadOnlyCollection<int> otherEntryPorts)
        {
            State = state;
            Port = port;
            OtherEntryPorts = otherEntryPorts;
        }

        public GameTelemetryState State { get; }

        /// <summary>The port the app's entries name, when there are some and they agree on one. Null otherwise.</summary>
        public int? Port { get; }

        /// <summary>Every port another entry in <c>config.json</c> names, switched on or not, for picking a free port.</summary>
        public IReadOnlyCollection<int> OtherEntryPorts { get; }
    }

    /// <summary>A change to the game's files that was refused or failed. The message says why, for the log.</summary>
    public sealed class GameConfigException : Exception
    {
        public GameConfigException()
        {
        }

        public GameConfigException(string message)
            : base(message)
        {
        }

        public GameConfigException(string message, Exception inner)
            : base(message, inner)
        {
        }
    }

    /// <summary>
    /// The app's two entries in the game's <c>config.json</c> and its structure file, <c>udp\rivaltower.json</c>. It looks
    /// at the files only when asked, and changes them only through <see cref="SwitchOn"/>, <see cref="MoveToPort"/> and
    /// <see cref="Remove"/>. Every other entry keeps its exact bytes.
    /// </summary>
    public sealed class GameTelemetryConfig
    {
        public const string ConfigFileName = "config.json";

        /// <summary>The copy of <c>config.json</c> made before the app's first change. It is never overwritten.</summary>
        public const string BackupFileName = "config.rivaltower-backup.json";

        /// <summary>Where the game is to send the packets: this PC.</summary>
        public const string Ip = "127.0.0.1";

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        private readonly IGameFolders _folders;

        public GameTelemetryConfig(IGameFolders folders) => _folders = folders;

        private string Folder => _folders.TelemetryFolder;
        private string ConfigPath => Path.Combine(Folder, ConfigFileName);
        private string BackupPath => Path.Combine(Folder, BackupFileName);
        private string StructurePath => Path.Combine(Folder, "udp", TelemetryStructure.Id + ".json");

        /// <summary>
        /// Reads the files and says what state they are in. Throws <see cref="GameConfigException"/> when a file is there
        /// but cannot be opened, such as while another program holds it.
        /// </summary>
        public GameTelemetryStatus Check() => Guard(() =>
        {
            if (!File.Exists(ConfigPath))
                return new GameTelemetryStatus(GameTelemetryState.FolderMissing, null, Array.Empty<int>());
            var file = Read();
            if (file == null)
                return new GameTelemetryStatus(GameTelemetryState.ConfigDamaged, null, Array.Empty<int>());

            var ours = file.Entries.Where(IsOurs).ToList();
            var others = file.Entries.Where(e => !IsOurs(e)).ToList();
            var otherPorts = others.Where(e => e.Port != null).Select(e => e.Port!.Value).Distinct().ToList();
            var ports = ours.Select(e => e.Port).Distinct().ToList();
            // Only a port UDP can use, so a caller can hand it straight to SwitchOn.
            var port = ports.Count == 1 && ports[0] is >= 1 and <= 65535 ? ports[0] : null;

            var inPlace = port != null && ours.Count == TelemetryStructure.Packets.Count &&
                TelemetryStructure.Packets.All(p => ours.Count(e => IsRight(e, p, port.Value)) == 1) &&
                StructureFileIsRight();
            if (!inPlace)
                return new GameTelemetryStatus(GameTelemetryState.NotSwitchedOn, port, otherPorts);
            if (others.Any(e => e.Enabled && e.Port == port))
                return new GameTelemetryStatus(GameTelemetryState.PortTaken, port, otherPorts);
            return new GameTelemetryStatus(GameTelemetryState.InPlace, port, otherPorts);
        });

        /// <summary>
        /// Writes the structure file, then adds the two entries to <c>config.json</c> on this port, or rewrites the ones
        /// there so that one of each is left, where it was. Throws <see cref="GameConfigException"/> when the folder is
        /// missing, the config is damaged, or a file cannot be written or does not read back as written.
        /// </summary>
        public void SwitchOn(int port)
        {
            if (port < 1 || port > 65535)
                throw new ArgumentOutOfRangeException(nameof(port), port, "A port is 1 to 65535.");
            Guard(() =>
            {
                var file = ReadForChange();
                WriteStructureFile();
                var items = new List<GameConfigListItem>();
                var done = new HashSet<string>();
                for (var i = 0; i < file.Entries.Count; i++)
                {
                    var entry = file.Entries[i];
                    var packet = TelemetryStructure.Packets.FirstOrDefault(p => p.Id == entry.Packet);
                    if (!IsOurs(entry))
                        items.Add(GameConfigListItem.Keep(i));
                    else if (packet != null && done.Add(packet.Id))
                        items.Add(GameConfigListItem.Rewrite(i, Render(file, file.LineIndent(entry.Start), packet, port)));
                }
                foreach (var packet in TelemetryStructure.Packets.Where(p => !done.Contains(p.Id)))
                    items.Add(GameConfigListItem.Add(Render(file, file.NewEntryIndent, packet, port)));
                WriteConfig(file, items);
                return 0;
            });
        }

        /// <summary>
        /// Moves both entries to this port. It is <see cref="SwitchOn"/>: rewriting the entries is how the port changes,
        /// and it repairs anything else wrong on the way.
        /// </summary>
        public void MoveToPort(int port) => SwitchOn(port);

        /// <summary>
        /// Deletes the app's entries from <c>config.json</c>, then the structure file. Changes nothing when the config
        /// is damaged, and throws <see cref="GameConfigException"/> then, or when a file cannot be written.
        /// </summary>
        public void Remove() => Guard(() =>
        {
            if (File.Exists(ConfigPath))
            {
                var file = ReadForChange();
                // With nothing of the app's to take out, the file stays as it is, spacing in an empty list included.
                if (file.Entries.Any(IsOurs))
                {
                    var items = Enumerable.Range(0, file.Entries.Count)
                        .Where(i => !IsOurs(file.Entries[i]))
                        .Select(GameConfigListItem.Keep)
                        .ToList();
                    WriteConfig(file, items);
                }
            }
            if (File.Exists(StructurePath))
                File.Delete(StructurePath);
            return 0;
        });

        private static bool IsOurs(GameConfigEntry entry) => entry.Structure == TelemetryStructure.Id;

        private static bool IsRight(GameConfigEntry entry, TelemetryPacketLayout packet, int port) =>
            entry.Packet == packet.Id && entry.Ip == Ip && entry.Port == port && entry.FrequencyHz == packet.FrequencyHz && entry.Enabled;

        private static string Render(GameConfigText file, string indent, TelemetryPacketLayout packet, int port) =>
            file.RenderEntry(indent, TelemetryStructure.Id, packet.Id, Ip, port, packet.FrequencyHz, enabled: true);

        private static byte[] StructureBytes() => Utf8.GetBytes(TelemetryStructure.RenderFile());

        private bool StructureFileIsRight() =>
            File.Exists(StructurePath) && File.ReadAllBytes(StructurePath).SequenceEqual(StructureBytes());

        /// <summary>The config's text, or null when it is not UTF-8 or not JSON of the expected shape.</summary>
        private GameConfigText? Read()
        {
            var bytes = File.ReadAllBytes(ConfigPath);
            var skip = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            string text;
            try
            {
                text = Utf8.GetString(bytes, skip, bytes.Length - skip);
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
            return GameConfigText.Parse(text);
        }

        private GameConfigText ReadForChange()
        {
            if (!File.Exists(ConfigPath))
                throw new GameConfigException($"There is no {ConfigFileName} in {Folder}. The game makes it on its first start.");
            return Read() ?? throw new GameConfigException($"{ConfigFileName} in {Folder} is damaged, so the app changed nothing.");
        }

        private void WriteStructureFile()
        {
            var bytes = StructureBytes();
            if (StructureFileIsRight())
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(StructurePath)!);
            File.WriteAllBytes(StructurePath, bytes);
            if (!File.ReadAllBytes(StructurePath).SequenceEqual(bytes))
                throw new GameConfigException($"{StructurePath} did not read back as it was written.");
        }

        private void WriteConfig(GameConfigText file, IReadOnlyList<GameConfigListItem> items)
        {
            var text = file.WithList(items);
            if (text == file.Text)
                return;

            // The edit keeps the other entries by construction. This makes sure of it before anything is written.
            var written = GameConfigText.Parse(text);
            var keptBefore = file.Entries.Where(e => !IsOurs(e)).Select(file.TextOf);
            if (written == null || !written.Entries.Where(e => !IsOurs(e)).Select(written.TextOf).SequenceEqual(keptBefore))
                throw new GameConfigException($"The change to {ConfigFileName} would have altered other entries, so the app changed nothing.");

            if (!File.Exists(BackupPath))
                File.Copy(ConfigPath, BackupPath);
            var bytes = Utf8.GetBytes(text);
            File.WriteAllBytes(ConfigPath, bytes);
            if (!File.ReadAllBytes(ConfigPath).SequenceEqual(bytes))
                throw new GameConfigException($"{ConfigFileName} did not read back as it was written. The copy from before the app's first change is {BackupFileName}.");
        }

        private static T Guard<T>(Func<T> work)
        {
            try
            {
                return work();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                throw new GameConfigException(e.Message, e);
            }
        }
    }
}
