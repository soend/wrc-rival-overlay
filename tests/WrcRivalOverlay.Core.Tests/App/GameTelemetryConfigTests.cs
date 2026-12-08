using System.Text;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public sealed class GameTelemetryConfigTests : IDisposable
{
    private static readonly string FixtureFolder =
        Path.Combine(Fixtures.RepoRoot, "tests", "WrcRivalOverlay.Core.Tests", "App", "GameConfig");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "wrc-game-config-" + Guid.NewGuid().ToString("N"));
    private readonly string _folder;
    private readonly GameTelemetryConfig _config;

    public GameTelemetryConfigTests()
    {
        _folder = Path.Combine(_root, "My Games", "WRC", "telemetry");
        _config = new GameTelemetryConfig(new FixedFolders(_folder));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string ConfigPath => Path.Combine(_folder, "config.json");
    private string BackupPath => Path.Combine(_folder, "config.rivaltower-backup.json");
    private string StructurePath => Path.Combine(_folder, "udp", "rivaltower.json");

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(FixtureFolder, name));

    private static string FixtureText(string name) => Encoding.UTF8.GetString(Fixture(name));

    private void UseConfig(string fixture) => UseConfigText(FixtureText(fixture));

    private void UseConfigText(string text)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(ConfigPath, Encoding.UTF8.GetBytes(text));
    }

    private void WriteStructureFile()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StructurePath)!);
        File.WriteAllBytes(StructurePath, Encoding.UTF8.GetBytes(TelemetryStructure.RenderFile()));
    }

    private string ConfigText() => Encoding.UTF8.GetString(File.ReadAllBytes(ConfigPath));

    private static string Entry(string packet, int port, int frequencyHz, string indent, string unit, string newline) =>
        "{" + newline +
        indent + unit + "\"structure\": \"rivaltower\"," + newline +
        indent + unit + "\"packet\": \"" + packet + "\"," + newline +
        indent + unit + "\"ip\": \"127.0.0.1\"," + newline +
        indent + unit + "\"port\": " + port + "," + newline +
        indent + unit + "\"frequencyHz\": " + frequencyHz + "," + newline +
        indent + unit + "\"bEnabled\": true" + newline +
        indent + "}";

    private static void AssertLineEndings(string text, string newline)
    {
        var lines = text.Split('\n');
        foreach (var line in lines.Take(lines.Length - 1))
            Assert.Equal(newline == "\r\n", line.EndsWith('\r'));
        Assert.DoesNotContain("\r", lines[^1]);
    }

    // ---- Check ----

    [Fact]
    public void A_missing_telemetry_folder_asks_for_the_game_to_start_once()
    {
        Assert.Equal(GameTelemetryState.FolderMissing, _config.Check().State);
    }

    [Fact]
    public void A_folder_without_config_json_counts_as_missing_too()
    {
        Directory.CreateDirectory(_folder);

        Assert.Equal(GameTelemetryState.FolderMissing, _config.Check().State);
    }

    [Fact]
    public void A_config_that_is_not_json_is_damaged()
    {
        UseConfig("damaged.json");

        Assert.Equal(GameTelemetryState.ConfigDamaged, _config.Check().State);
    }

    [Theory]
    [InlineData("{ \"schema\": 2 }")]
    [InlineData("{ \"udp\": { \"packets\": 3 } }")]
    [InlineData("[]")]
    [InlineData("{ \"udp\": { \"packets\": [] } } // a comment")]
    [InlineData("{ \"udp\": { \"packets\": [] }, \"udp\": { \"packets\": [] } }")]
    public void A_config_without_one_plain_packets_list_is_damaged(string text)
    {
        UseConfigText(text);

        Assert.Equal(GameTelemetryState.ConfigDamaged, _config.Check().State);
    }

    [Fact]
    public void SimHubs_entries_alone_mean_telemetry_is_not_switched_on()
    {
        UseConfig("simhub.json");

        var status = _config.Check();

        Assert.Equal(GameTelemetryState.NotSwitchedOn, status.State);
        Assert.Null(status.Port);
        Assert.Equal(new[] { 20777, 20778, 29888, 29889 }, status.OtherEntryPorts.OrderBy(p => p));
    }

    [Fact]
    public void Both_entries_and_the_structure_file_are_in_place()
    {
        UseConfig("app-in-place.json");
        WriteStructureFile();

        var status = _config.Check();

        Assert.Equal(GameTelemetryState.InPlace, status.State);
        Assert.Equal(20888, status.Port);
        Assert.Equal(new[] { 20777, 20778, 20790, 29888, 29889 }, status.OtherEntryPorts.OrderBy(p => p));
    }

    [Fact]
    public void The_entries_without_the_structure_file_are_not_in_place()
    {
        UseConfig("app-in-place.json");

        var status = _config.Check();

        Assert.Equal(GameTelemetryState.NotSwitchedOn, status.State);
        Assert.Equal(20888, status.Port);
    }

    [Fact]
    public void A_structure_file_from_another_version_is_not_in_place()
    {
        UseConfig("app-in-place.json");
        WriteStructureFile();
        File.WriteAllText(StructurePath, TelemetryStructure.RenderFile().Replace("\n", "\r\n"));

        Assert.Equal(GameTelemetryState.NotSwitchedOn, _config.Check().State);
    }

    [Theory]
    [InlineData("app-disabled.json")]
    [InlineData("app-wrong-frequency.json")]
    [InlineData("app-wrong-ip.json")]
    public void An_entry_switched_off_or_sent_wrong_is_not_in_place(string fixture)
    {
        UseConfig(fixture);
        WriteStructureFile();

        Assert.Equal(GameTelemetryState.NotSwitchedOn, _config.Check().State);
    }

    [Fact]
    public void Entries_on_two_ports_are_not_in_place()
    {
        UseConfigText(FixtureText("app-in-place.json").Replace(
            "\"packet\": \"session_start\",\r\n        \"ip\": \"127.0.0.1\",\r\n        \"port\": 20888",
            "\"packet\": \"session_start\",\r\n        \"ip\": \"127.0.0.1\",\r\n        \"port\": 20889"));
        WriteStructureFile();

        var status = _config.Check();

        Assert.Equal(GameTelemetryState.NotSwitchedOn, status.State);
        Assert.Null(status.Port);
    }

    [Fact]
    public void A_second_set_of_the_apps_entries_is_not_in_place()
    {
        var text = FixtureText("app-in-place.json");
        var update = Entry("session_update", 20888, -1, "      ", "  ", "\r\n");
        UseConfigText(text.Replace(update, update + ",\r\n      " + update));
        WriteStructureFile();

        Assert.Equal(GameTelemetryState.NotSwitchedOn, _config.Check().State);
    }

    [Fact]
    public void Another_enabled_entry_on_the_apps_port_takes_it()
    {
        UseConfig("app-port-clash.json");
        WriteStructureFile();

        var status = _config.Check();

        Assert.Equal(GameTelemetryState.PortTaken, status.State);
        Assert.Equal(20888, status.Port);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(70000)]
    public void Entries_on_a_port_UDP_cannot_use_report_no_port(int port)
    {
        UseConfigText(FixtureText("app-in-place.json").Replace("\"port\": 20888", "\"port\": " + port));
        WriteStructureFile();

        var status = _config.Check();

        Assert.Equal(GameTelemetryState.NotSwitchedOn, status.State);
        Assert.Null(status.Port);
    }

    [Fact]
    public void A_disabled_entry_on_the_apps_port_does_not_take_it()
    {
        UseConfigText(FixtureText("app-port-clash.json").Replace(
            "\"port\": 20888,\r\n        \"frequencyHz\": 60,\r\n        \"bEnabled\": true",
            "\"port\": 20888,\r\n        \"frequencyHz\": 60,\r\n        \"bEnabled\": false"));
        WriteStructureFile();

        Assert.Equal(GameTelemetryState.InPlace, _config.Check().State);
    }

    // ---- SwitchOn ----

    [Fact]
    public void Switching_on_adds_the_two_entries_after_the_others_as_SimHub_writes_them()
    {
        UseConfig("simhub-and-other-tools.json");

        _config.SwitchOn(20888);

        Assert.Equal(Fixture("app-in-place.json"), File.ReadAllBytes(ConfigPath));
        Assert.Equal(GameTelemetryState.InPlace, _config.Check().State);
    }

    [Fact]
    public void Switching_on_keeps_CRLF_and_the_missing_last_newline()
    {
        UseConfig("simhub.json");
        var before = ConfigText();

        _config.SwitchOn(20888);

        var after = ConfigText();
        const string close = "\r\n    ]\r\n  },";
        var added = ",\r\n      " + Entry("session_start", 20888, 0, "      ", "  ", "\r\n") +
            ",\r\n      " + Entry("session_update", 20888, -1, "      ", "  ", "\r\n");
        Assert.Equal(before.Replace(close, added + close), after);
        AssertLineEndings(after, "\r\n");
        Assert.EndsWith("}", after);
    }

    [Fact]
    public void Switching_on_keeps_LF_and_the_last_newline()
    {
        UseConfig("simhub-lf.json");
        var before = ConfigText();

        _config.SwitchOn(20888);

        var after = ConfigText();
        const string close = "\n    ]\n  },";
        var added = ",\n      " + Entry("session_start", 20888, 0, "      ", "  ", "\n") +
            ",\n      " + Entry("session_update", 20888, -1, "      ", "  ", "\n");
        Assert.Equal(before.Replace(close, added + close), after);
        AssertLineEndings(after, "\n");
        Assert.EndsWith("}\n", after);
    }

    [Fact]
    public void Switching_on_in_the_games_own_file_follows_its_four_space_indent()
    {
        UseConfig("game-default.json");
        var before = ConfigText();

        _config.SwitchOn(20888);

        const string close = "\n        ]\n    },";
        var added = ",\n            " + Entry("session_start", 20888, 0, "            ", "    ", "\n") +
            ",\n            " + Entry("session_update", 20888, -1, "            ", "    ", "\n");
        Assert.Equal(before.Replace(close, added + close), ConfigText());
        Assert.Equal(GameTelemetryState.InPlace, _config.Check().State);
    }

    [Fact]
    public void Switching_on_writes_the_structure_file_with_no_byte_order_mark()
    {
        UseConfig("simhub.json");

        _config.SwitchOn(20888);

        Assert.Equal(Encoding.UTF8.GetBytes(TelemetryStructure.RenderFile()), File.ReadAllBytes(StructurePath));
        Assert.NotEqual(0xEF, File.ReadAllBytes(ConfigPath)[0]);
    }

    [Fact]
    public void A_byte_order_mark_is_read_past_and_not_written_back()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(ConfigPath, new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Fixture("simhub.json")).ToArray());

        _config.SwitchOn(20888);

        Assert.Equal((byte)'{', File.ReadAllBytes(ConfigPath)[0]);
        Assert.Equal(GameTelemetryState.InPlace, _config.Check().State);
    }

    [Fact]
    public void The_first_change_saves_a_copy_that_later_changes_leave_alone()
    {
        UseConfig("simhub.json");

        _config.SwitchOn(20888);
        Assert.Equal(Fixture("simhub.json"), File.ReadAllBytes(BackupPath));

        _config.MoveToPort(20889);
        _config.Remove();
        Assert.Equal(Fixture("simhub.json"), File.ReadAllBytes(BackupPath));
    }

    [Fact]
    public void An_existing_copy_is_never_overwritten()
    {
        UseConfig("simhub.json");
        File.WriteAllText(BackupPath, "older copy");

        _config.SwitchOn(20888);

        Assert.Equal("older copy", File.ReadAllText(BackupPath));
    }

    [Theory]
    [InlineData("app-disabled.json")]
    [InlineData("app-wrong-ip.json")]
    public void Switching_on_repairs_the_entries_where_they_are(string fixture)
    {
        // These fixtures are app-in-place.json with one value wrong, so the repair gives that file back byte for byte.
        UseConfig(fixture);

        _config.SwitchOn(20888);

        Assert.Equal(Fixture("app-in-place.json"), File.ReadAllBytes(ConfigPath));
        Assert.Equal(GameTelemetryState.InPlace, _config.Check().State);
    }

    [Fact]
    public void A_repair_in_the_middle_leaves_the_entries_after_it_as_they_were()
    {
        UseConfig("app-wrong-frequency.json");
        var before = ConfigText();

        _config.SwitchOn(20888);

        Assert.Equal(before.Replace("\"frequencyHz\": 60,\r\n        \"bEnabled\": true\r\n      },\r\n      {\r\n        \"structure\": \"custom2\"",
            "\"frequencyHz\": -1,\r\n        \"bEnabled\": true\r\n      },\r\n      {\r\n        \"structure\": \"custom2\""), ConfigText());
    }

    [Fact]
    public void Switching_on_never_leaves_a_second_set()
    {
        var text = FixtureText("app-disabled.json");
        var start = Entry("session_start", 20888, 0, "      ", "  ", "\r\n");
        UseConfigText(text.Replace(start, start + ",\r\n      " + start));

        _config.SwitchOn(20888);

        Assert.Equal(2, CountOf(ConfigText(), "\"rivaltower\""));
        Assert.Equal(FixtureText("app-in-place.json"), ConfigText());
    }

    [Fact]
    public void Switching_on_twice_changes_nothing_the_second_time()
    {
        UseConfig("simhub.json");
        _config.SwitchOn(20888);
        var once = File.ReadAllBytes(ConfigPath);

        _config.SwitchOn(20888);

        Assert.Equal(once, File.ReadAllBytes(ConfigPath));
    }

    [Fact]
    public void Other_entries_keep_their_exact_text_however_they_are_written()
    {
        const string odd = "{\"structure\":\"x\\/y\",  \"port\":2.0e4,\"ip\":\"\\u0031\"}";
        UseConfigText("{\n  \"udp\": {\n    \"packets\": [\n      " + odd + " ,\n      {\"structure\": \"rivaltower\", \"packet\": \"session_end\"}\n    ]\n  }\n}");

        _config.SwitchOn(20888);

        var after = ConfigText();
        Assert.StartsWith("{\n  \"udp\": {\n    \"packets\": [\n      " + odd + ",\n      {\n", after);
        Assert.Equal(GameTelemetryState.InPlace, _config.Check().State);
    }

    [Fact]
    public void A_line_of_only_spaces_does_not_set_the_indent()
    {
        UseConfigText("{\n   \n  \"udp\": {\n    \"packets\": []\n  }\n}");

        _config.SwitchOn(20888);

        Assert.Contains("\"packets\": [\n      {\n        \"structure\": \"rivaltower\",", ConfigText());
    }

    [Fact]
    public void A_number_too_large_for_any_integer_in_another_entry_is_kept_as_it_is()
    {
        const string huge = "\"port\": 123456789012345678901234567890";
        UseConfigText(FixtureText("simhub.json").Replace("\"port\": 20777", huge));

        Assert.Equal(GameTelemetryState.NotSwitchedOn, _config.Check().State);
        _config.SwitchOn(20888);

        Assert.Contains(huge, ConfigText());
        Assert.Equal(GameTelemetryState.InPlace, _config.Check().State);
    }

    [Fact]
    public void Switching_on_fills_an_empty_packets_list()
    {
        UseConfigText("{\r\n  \"schema\": 2,\r\n  \"udp\": {\r\n    \"packets\": []\r\n  }\r\n}");

        _config.SwitchOn(20888);

        Assert.Equal("{\r\n  \"schema\": 2,\r\n  \"udp\": {\r\n    \"packets\": [\r\n      " +
            Entry("session_start", 20888, 0, "      ", "  ", "\r\n") + ",\r\n      " +
            Entry("session_update", 20888, -1, "      ", "  ", "\r\n") + "\r\n    ]\r\n  }\r\n}", ConfigText());
    }

    [Fact]
    public void A_damaged_config_is_left_alone()
    {
        UseConfig("damaged.json");

        var failure = Assert.Throws<GameConfigException>(() => _config.SwitchOn(20888));

        Assert.Contains("damaged", failure.Message, StringComparison.Ordinal);
        Assert.Equal(Fixture("damaged.json"), File.ReadAllBytes(ConfigPath));
        Assert.False(File.Exists(BackupPath));
        Assert.False(File.Exists(StructurePath));
    }

    [Fact]
    public void Switching_on_without_the_folder_creates_nothing()
    {
        Assert.Throws<GameConfigException>(() => _config.SwitchOn(20888));

        Assert.False(Directory.Exists(_folder));
    }

    // ---- MoveToPort ----

    [Fact]
    public void Moving_changes_the_port_of_both_entries_and_nothing_else()
    {
        UseConfig("app-port-clash.json");
        WriteStructureFile();
        var before = ConfigText();

        _config.MoveToPort(20889);

        var start = Entry("session_start", 20888, 0, "      ", "  ", "\r\n");
        var update = Entry("session_update", 20888, -1, "      ", "  ", "\r\n");
        Assert.Equal(before
            .Replace(start, Entry("session_start", 20889, 0, "      ", "  ", "\r\n"))
            .Replace(update, Entry("session_update", 20889, -1, "      ", "  ", "\r\n")), ConfigText());
        var status = _config.Check();
        Assert.Equal(GameTelemetryState.InPlace, status.State);
        Assert.Equal(20889, status.Port);
    }

    // ---- Remove ----

    [Fact]
    public void Removing_takes_out_both_entries_and_the_structure_file()
    {
        UseConfig("app-in-place.json");
        WriteStructureFile();

        _config.Remove();

        Assert.Equal(Fixture("simhub-and-other-tools.json"), File.ReadAllBytes(ConfigPath));
        Assert.False(File.Exists(StructurePath));
        Assert.Equal(Fixture("app-in-place.json"), File.ReadAllBytes(BackupPath));
        Assert.Equal(GameTelemetryState.NotSwitchedOn, _config.Check().State);
    }

    [Fact]
    public void Removing_entries_in_the_middle_keeps_the_others_as_they_were()
    {
        UseConfig("app-wrong-frequency.json");

        _config.Remove();

        Assert.Equal(Fixture("simhub-and-other-tools.json"), File.ReadAllBytes(ConfigPath));
    }

    [Fact]
    public void Removing_the_only_entries_leaves_an_empty_list()
    {
        UseConfigText("{\n  \"udp\": {\n    \"packets\": [\n      " + Entry("session_start", 20888, 0, "      ", "  ", "\n") + "\n    ]\n  }\n}\n");

        _config.Remove();

        Assert.Equal("{\n  \"udp\": {\n    \"packets\": []\n  }\n}\n", ConfigText());
    }

    [Fact]
    public void Removing_from_an_empty_list_spread_over_lines_does_not_touch_the_config()
    {
        const string text = "{\r\n  \"udp\": {\r\n    \"packets\": [\r\n    ]\r\n  }\r\n}";
        UseConfigText(text);

        _config.Remove();

        Assert.Equal(text, ConfigText());
        Assert.False(File.Exists(BackupPath));
    }

    [Fact]
    public void Removing_when_there_is_nothing_to_remove_does_not_touch_the_config()
    {
        UseConfig("simhub.json");
        WriteStructureFile();

        _config.Remove();

        Assert.Equal(Fixture("simhub.json"), File.ReadAllBytes(ConfigPath));
        Assert.False(File.Exists(BackupPath));
        Assert.False(File.Exists(StructurePath));
    }

    [Fact]
    public void Removing_from_a_damaged_config_changes_nothing()
    {
        UseConfig("damaged.json");
        WriteStructureFile();

        Assert.Throws<GameConfigException>(() => _config.Remove());

        Assert.Equal(Fixture("damaged.json"), File.ReadAllBytes(ConfigPath));
        Assert.True(File.Exists(StructurePath));
    }

    [Fact]
    public void The_telemetry_folder_is_under_My_Games_in_Documents()
    {
        Assert.Equal(Path.Combine("docs", "My Games", "WRC", "telemetry"), GameFolders.TelemetryFolderIn("docs"));
    }

    private static int CountOf(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + 1, StringComparison.Ordinal))
            count++;
        return count;
    }

    private sealed class FixedFolders : IGameFolders
    {
        public FixedFolders(string telemetryFolder) => TelemetryFolder = telemetryFolder;

        public string TelemetryFolder { get; }
    }
}
