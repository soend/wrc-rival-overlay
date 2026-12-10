using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>One packet from a telemetry save, with the time it arrived.</summary>
    public sealed class SavedPacket
    {
        public SavedPacket(long milliseconds, byte[] bytes)
        {
            Milliseconds = milliseconds;
            Bytes = bytes;
        }

        /// <summary>Milliseconds from the start of the app that saved it.</summary>
        public long Milliseconds { get; }

        public byte[] Bytes { get; }
    }

    /// <summary>
    /// Reads a telemetry save: line 1 is <c># rivaltower v1</c>, and each line after it is one packet, the milliseconds
    /// since the app started, a space, then the packet's bytes in hex, none for an empty datagram. The version line lets
    /// a later structure change leave old saves readable, or refuse them clearly.
    /// </summary>
    public static class TelemetrySaveFile
    {
        private const string Prefix = "# " + TelemetryStructure.Id + " ";
        private const string Version = "v1";

        /// <summary>The first line of every save this version writes.</summary>
        public const string FirstLine = Prefix + Version;

        /// <summary>
        /// Whether the file's first line names the structure, whatever its version. Plain text and gzip both count,
        /// told apart by their content. A CSV recording is not a save.
        /// </summary>
        public static bool IsSave(string path)
        {
            using (var reader = OpenText(path))
                return reader.ReadLine() is string line && line.StartsWith(Prefix, StringComparison.Ordinal);
        }

        /// <summary>
        /// Reads a save, plain text or gzip, one packet at a time. The first line is checked before this returns.
        /// </summary>
        /// <exception cref="InvalidDataException">The file is not a save, is another version, or a line is damaged.</exception>
        public static IEnumerable<SavedPacket> ReadFile(string path)
        {
            using (var reader = OpenText(path))
                Check(reader.ReadLine());
            return ReadFileLines(path);
        }

        /// <summary>Reads a save from text. The first line is checked before this returns, the rest as it is read.</summary>
        /// <exception cref="InvalidDataException">The text is not a save, is another version, or a line is damaged.</exception>
        public static IEnumerable<SavedPacket> Read(TextReader reader)
        {
            Check(reader.ReadLine());
            return Lines(reader);
        }

        private static IEnumerable<SavedPacket> ReadFileLines(string path)
        {
            using (var reader = OpenText(path))
            {
                reader.ReadLine();
                foreach (var packet in Lines(reader))
                    yield return packet;
            }
        }

        private static void Check(string? line)
        {
            if (line == FirstLine)
                return;
            if (line != null && line.StartsWith(Prefix, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"This telemetry save is version {line.Substring(Prefix.Length)}. This version of the app reads {Version} only.");
            }
            throw new InvalidDataException($"This is not a telemetry save. Its first line is not \"{FirstLine}\".");
        }

        private static IEnumerable<SavedPacket> Lines(TextReader reader)
        {
            var number = 1;
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                number++;
                if (line.Length == 0)
                    continue;
                yield return Parse(line) ?? throw new InvalidDataException(
                    $"Line {number} of the telemetry save is not a time and a packet in hex: {line}");
            }
        }

        private static SavedPacket? Parse(string line)
        {
            var space = line.IndexOf(' ');
            // Up to 18 digits, which always fit a long.
            if (space <= 0 || space > 18)
                return null;
            long milliseconds = 0;
            for (var i = 0; i < space; i++)
            {
                if (line[i] < '0' || line[i] > '9')
                    return null;
                milliseconds = (milliseconds * 10) + (line[i] - '0');
            }
            // No hex at all is an empty datagram, which the writer saves like any other.
            var hex = line.Length - space - 1;
            if (hex % 2 != 0)
                return null;
            var bytes = new byte[hex / 2];
            for (var i = 0; i < bytes.Length; i++)
            {
                var high = Nibble(line[space + 1 + (2 * i)]);
                var low = Nibble(line[space + 2 + (2 * i)]);
                if (high < 0 || low < 0)
                    return null;
                bytes[i] = (byte)((high << 4) | low);
            }
            return new SavedPacket(milliseconds, bytes);
        }

        private static int Nibble(char c)
        {
            if (c >= '0' && c <= '9')
                return c - '0';
            if (c >= 'a' && c <= 'f')
                return c - 'a' + 10;
            if (c >= 'A' && c <= 'F')
                return c - 'A' + 10;
            return -1;
        }

        /// <summary>Opens the file as text, through gzip when it starts with gzip's two magic bytes.</summary>
        private static StreamReader OpenText(string path)
        {
            var file = File.OpenRead(path);
            try
            {
                var zipped = file.ReadByte() == 0x1f && file.ReadByte() == 0x8b;
                file.Position = 0;
                var stream = zipped ? new GZipStream(file, CompressionMode.Decompress) : (Stream)file;
                return new StreamReader(stream, new UTF8Encoding(false));
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }
    }

    /// <summary>
    /// Writes a telemetry save in the format <see cref="TelemetrySaveFile"/> reads. Lines end in <c>\n</c> on every
    /// machine. Not thread safe.
    /// </summary>
    public sealed class TelemetrySaveWriter : IDisposable
    {
        private readonly TextWriter _writer;
        private readonly StringBuilder _line = new StringBuilder();

        /// <summary>Writes the first line at once. Disposing this disposes <paramref name="writer"/>.</summary>
        public TelemetrySaveWriter(TextWriter writer)
        {
            _writer = writer;
            _writer.Write(TelemetrySaveFile.FirstLine + "\n");
        }

        /// <param name="milliseconds">Milliseconds since the app started.</param>
        /// <param name="packet">The datagram's bytes, as they arrived.</param>
        public void Write(long milliseconds, byte[] packet)
        {
            _line.Clear();
            _line.Append(milliseconds.ToString(CultureInfo.InvariantCulture)).Append(' ');
            foreach (var b in packet)
                _line.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            _line.Append('\n');
            _writer.Write(_line.ToString());
        }

        public void Flush() => _writer.Flush();

        public void Dispose() => _writer.Dispose();
    }
}
