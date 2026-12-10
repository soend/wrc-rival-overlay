using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>One entry of <c>udp.packets</c> in the game's <c>config.json</c>, and where its text sits in the file.</summary>
    internal sealed class GameConfigEntry
    {
        public GameConfigEntry(int start, int end, JToken value)
        {
            Start = start;
            End = end;
            if (value is JObject entry)
            {
                Structure = Text(entry["structure"]);
                Packet = Text(entry["packet"]);
                Ip = Text(entry["ip"]);
                Port = Whole(entry["port"]);
                FrequencyHz = Whole(entry["frequencyHz"]);
                Enabled = entry["bEnabled"]?.Type == JTokenType.Boolean && (bool)entry["bEnabled"]!;
            }
        }

        /// <summary>The index of the entry's first character in the file's text.</summary>
        public int Start { get; }

        /// <summary>The index just past the entry's last character.</summary>
        public int End { get; }

        public string? Structure { get; }
        public string? Packet { get; }
        public string? Ip { get; }
        public int? Port { get; }
        public int? FrequencyHz { get; }

        /// <summary>True only when <c>bEnabled</c> is there and true.</summary>
        public bool Enabled { get; }

        private static string? Text(JToken? token) => token?.Type == JTokenType.String ? (string?)token : null;

        // Json.NET keeps an integer beyond the range of a long as a BigInteger, which counts as no number here.
        private static int? Whole(JToken? token) =>
            token is JValue { Value: long number } && number >= int.MinValue && number <= int.MaxValue ? (int)number : (int?)null;
    }

    /// <summary>One entry of the list a change writes: an entry the file has, kept or rewritten, or a new one.</summary>
    internal sealed class GameConfigListItem
    {
        private GameConfigListItem(int? original, string? text)
        {
            Original = original;
            Text = text;
        }

        /// <summary>The entry's index in the file as it was, or null for a new entry.</summary>
        public int? Original { get; }

        /// <summary>The entry's new text, or null to keep the text it has.</summary>
        public string? Text { get; }

        public static GameConfigListItem Keep(int original) => new GameConfigListItem(original, null);

        public static GameConfigListItem Rewrite(int original, string text) => new GameConfigListItem(original, text);

        public static GameConfigListItem Add(string text) => new GameConfigListItem(null, text);
    }

    /// <summary>
    /// The text of the game's <c>config.json</c> and where each entry of <c>udp.packets</c> sits in it. A change edits
    /// the text of the list and nothing else, so every other entry, and everything outside the list, keeps its exact
    /// bytes. Parsing the file and writing it out again would not: Json.NET writes numbers, escapes and spacing its own way.
    /// </summary>
    internal sealed class GameConfigText
    {
        private readonly int _listOpen;
        private readonly int _listClose;

        private GameConfigText(string text, int listOpen, int listClose, List<GameConfigEntry> entries)
        {
            Text = text;
            _listOpen = listOpen;
            _listClose = listClose;
            Entries = entries;
            NewLine = text.Contains("\r\n") ? "\r\n" : "\n";
            IndentUnit = FindIndentUnit(text);
        }

        public string Text { get; }

        /// <summary>The entries of <c>udp.packets</c> in file order.</summary>
        public IReadOnlyList<GameConfigEntry> Entries { get; }

        /// <summary><c>\r\n</c> when the file has any, as SimHub writes it, and <c>\n</c> otherwise.</summary>
        public string NewLine { get; }

        /// <summary>One step of indent, as the file's first indented line has it. Two spaces when no line is indented.</summary>
        public string IndentUnit { get; }

        /// <summary>The indent of a new entry: that of the last entry, or one step in from the list's line when it is empty.</summary>
        public string NewEntryIndent => Entries.Count > 0 ? LineIndent(Entries[Entries.Count - 1].Start) : LineIndent(_listOpen) + IndentUnit;

        /// <summary>The entry's text as it is in the file.</summary>
        public string TextOf(GameConfigEntry entry) => Text.Substring(entry.Start, entry.End - entry.Start);

        /// <summary>
        /// Reads the text, or returns null when it is not JSON or lacks one plain <c>udp.packets</c> list. The text must be
        /// strict JSON: no comments, no single quotes, no trailing commas, and <c>udp</c> and <c>packets</c> once each.
        /// </summary>
        public static GameConfigText? Parse(string text)
        {
            try
            {
                // Json.NET checks the whole text, numbers and escapes included. The scan below only finds the list.
                Load(text);
                var scan = new Scanner(text);
                var at = scan.Space(0);
                var root = scan.Members(at, out var end);
                if (scan.Space(end) != text.Length)
                    return null;
                var udp = Single(root, "udp");
                if (udp == null || text[udp.Value.Start] != '{')
                    return null;
                var packets = Single(scan.Members(udp.Value.Start, out _), "packets");
                if (packets == null || text[packets.Value.Start] != '[')
                    return null;
                var listOpen = packets.Value.Start;
                var entries = new List<GameConfigEntry>();
                var elements = scan.Elements(listOpen, out var listEnd);
                foreach (var (start, stop) in elements)
                    entries.Add(new GameConfigEntry(start, stop, Load(text.Substring(start, stop - start))));
                return new GameConfigText(text, listOpen, listEnd - 1, entries);
            }
            catch (Exception e) when (e is JsonException || e is FormatException)
            {
                return null;
            }
        }

        /// <summary>
        /// The file's text with the list made of these items, in this order. Kept entries keep their text, and an entry
        /// kept after another kept one keeps the comma and spacing in front of it. New and rewritten entries take the
        /// file's line ends. Everything before and after the list stays as it is.
        /// </summary>
        public string WithList(IReadOnlyList<GameConfigListItem> items)
        {
            var list = new StringBuilder();
            if (items.Count > 0)
            {
                var newIndent = NewEntryIndent;
                for (var i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    if (i == 0)
                        list.Append(Entries.Count > 0 ? Text.Substring(_listOpen + 1, Entries[0].Start - _listOpen - 1) : NewLine + newIndent);
                    else if (item.Original is int kept && kept > 0)
                        list.Append(Text, Entries[kept - 1].End, Entries[kept].Start - Entries[kept - 1].End);
                    else
                        list.Append(',').Append(NewLine).Append(newIndent);
                    list.Append(item.Text ?? TextOf(Entries[item.Original!.Value]));
                }
                list.Append(Entries.Count > 0
                    ? Text.Substring(Entries[Entries.Count - 1].End, _listClose - Entries[Entries.Count - 1].End)
                    : NewLine + LineIndent(_listOpen));
            }
            return Text.Substring(0, _listOpen + 1) + list + Text.Substring(_listClose);
        }

        /// <summary>
        /// An entry's text with its fields in the order SimHub and the game write them, starting at the given indent. The
        /// first line carries no indent, as it follows the comma and spacing in front of it.
        /// </summary>
        public string RenderEntry(string indent, string structure, string packet, string ip, int port, int frequencyHz, bool enabled)
        {
            var field = NewLine + indent + IndentUnit;
            return "{" +
                field + "\"structure\": " + JsonConvert.ToString(structure) + "," +
                field + "\"packet\": " + JsonConvert.ToString(packet) + "," +
                field + "\"ip\": " + JsonConvert.ToString(ip) + "," +
                field + "\"port\": " + port.ToString(CultureInfo.InvariantCulture) + "," +
                field + "\"frequencyHz\": " + frequencyHz.ToString(CultureInfo.InvariantCulture) + "," +
                field + "\"bEnabled\": " + (enabled ? "true" : "false") +
                NewLine + indent + "}";
        }

        /// <summary>The spaces and tabs at the start of the line this index is on.</summary>
        public string LineIndent(int index)
        {
            var lineStart = Text.LastIndexOf('\n', Math.Max(index - 1, 0)) + 1;
            var end = lineStart;
            while (end < Text.Length && (Text[end] == ' ' || Text[end] == '\t'))
                end++;
            return Text.Substring(lineStart, end - lineStart);
        }

        private static string FindIndentUnit(string text)
        {
            for (var newline = text.IndexOf('\n'); newline >= 0; newline = text.IndexOf('\n', newline + 1))
            {
                var end = newline + 1;
                while (end < text.Length && (text[end] == ' ' || text[end] == '\t'))
                    end++;
                // A line of only spaces says nothing about the indent.
                if (end > newline + 1 && end < text.Length && text[end] != '\r' && text[end] != '\n')
                    return text.Substring(newline + 1, end - newline - 1);
            }
            return "  ";
        }

        private static JToken Load(string text)
        {
            using (var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None })
            {
                var value = JToken.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (reader.Read())
                    throw new FormatException("More text after the JSON.");
                return value;
            }
        }

        private static (int Start, int End)? Single(List<(string Key, int Start, int End)> members, string key)
        {
            (int, int)? found = null;
            foreach (var member in members)
            {
                if (member.Key != key)
                    continue;
                if (found != null)
                    throw new FormatException($"\"{key}\" is there twice.");
                found = (member.Start, member.End);
            }
            return found;
        }

        /// <summary>Finds where values start and end in strict JSON. Throws <see cref="FormatException"/> on anything else.</summary>
        private sealed class Scanner
        {
            private readonly string _text;

            public Scanner(string text) => _text = text;

            public int Space(int at)
            {
                while (at < _text.Length && (_text[at] == ' ' || _text[at] == '\t' || _text[at] == '\r' || _text[at] == '\n'))
                    at++;
                return at;
            }

            /// <summary>The members of the object that opens at this index, with the raw text of each key.</summary>
            public List<(string Key, int Start, int End)> Members(int open, out int end)
            {
                Expect(open, '{');
                var members = new List<(string, int, int)>();
                var at = Space(open + 1);
                if (At(at) == '}')
                {
                    end = at + 1;
                    return members;
                }
                while (true)
                {
                    Expect(at, '"');
                    var keyEnd = SkipString(at);
                    var key = _text.Substring(at + 1, keyEnd - at - 2);
                    at = Space(keyEnd);
                    Expect(at, ':');
                    var start = Space(at + 1);
                    var stop = SkipValue(start);
                    members.Add((key, start, stop));
                    at = Space(stop);
                    if (At(at) == '}')
                    {
                        end = at + 1;
                        return members;
                    }
                    Expect(at, ',');
                    at = Space(at + 1);
                }
            }

            /// <summary>The elements of the list that opens at this index.</summary>
            public List<(int Start, int End)> Elements(int open, out int end)
            {
                Expect(open, '[');
                var elements = new List<(int, int)>();
                var at = Space(open + 1);
                if (At(at) == ']')
                {
                    end = at + 1;
                    return elements;
                }
                while (true)
                {
                    var stop = SkipValue(at);
                    elements.Add((at, stop));
                    at = Space(stop);
                    if (At(at) == ']')
                    {
                        end = at + 1;
                        return elements;
                    }
                    Expect(at, ',');
                    at = Space(at + 1);
                }
            }

            private int SkipValue(int at)
            {
                switch (At(at))
                {
                    case '{':
                        Members(at, out var objectEnd);
                        return objectEnd;
                    case '[':
                        Elements(at, out var listEnd);
                        return listEnd;
                    case '"':
                        return SkipString(at);
                    default:
                        // A number, true, false or null. Json.NET has already checked which.
                        var end = at;
                        while (end < _text.Length && (char.IsLetterOrDigit(_text[end]) || _text[end] == '-' || _text[end] == '+' || _text[end] == '.'))
                            end++;
                        if (end == at)
                            throw new FormatException($"No value at {at}.");
                        return end;
                }
            }

            private int SkipString(int at)
            {
                for (var i = at + 1; i < _text.Length; i++)
                {
                    if (_text[i] == '\\')
                        i++;
                    else if (_text[i] == '"')
                        return i + 1;
                    else if (_text[i] < ' ')
                        throw new FormatException($"A control character in a string at {i}.");
                }
                throw new FormatException("A string runs to the end of the file.");
            }

            private char At(int at) => at < _text.Length ? _text[at] : '\0';

            private void Expect(int at, char wanted)
            {
                if (At(at) != wanted)
                    throw new FormatException($"Expected {wanted} at {at}.");
            }
        }
    }
}
