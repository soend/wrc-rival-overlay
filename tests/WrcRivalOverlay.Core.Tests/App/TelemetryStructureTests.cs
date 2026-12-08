using Newtonsoft.Json.Linq;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public class TelemetryStructureTests
{
    [Fact]
    public void Both_packets_start_with_the_two_header_channels()
    {
        foreach (var packet in TelemetryStructure.Packets)
        {
            Assert.Equal(("packet_4cc", "fourcc", 0), Describe(packet.Channels[0]));
            Assert.Equal(("packet_uid", "uint64", 4), Describe(packet.Channels[1]));
        }
    }

    [Fact]
    public void The_start_packet_is_the_header_alone()
    {
        var start = TelemetryStructure.SessionStart;

        Assert.Equal("session_start", start.Id);
        Assert.Equal("sess", start.FourCc);
        Assert.Equal(0, start.FrequencyHz);
        Assert.Equal(2, start.Channels.Count);
        Assert.Equal(12, start.Length);
    }

    [Fact]
    public void The_update_packet_has_the_tower_channels_at_their_offsets()
    {
        var update = TelemetryStructure.SessionUpdate;

        Assert.Equal("session_update", update.Id);
        Assert.Equal("sesu", update.FourCc);
        Assert.Equal(-1, update.FrequencyHz);
        Assert.Equal(new[]
        {
            ("packet_4cc", "fourcc", 0),
            ("packet_uid", "uint64", 4),
            ("game_mode", "uint8", 12),
            ("stage_shakedown", "boolean", 13),
            ("route_id", "uint16", 14),
            ("vehicle_class_id", "uint16", 16),
            ("stage_current_time", "float32", 18),
            ("stage_progress", "float32", 22),
            ("stage_previous_split_time", "float32", 26),
            ("stage_result_status", "uint8", 30),
            ("stage_result_time", "float32", 31),
        }, update.Channels.Select(Describe));
        Assert.Equal(35, update.Length);
        Assert.Equal(31, update.Channel("stage_result_time").Offset);
    }

    [Fact]
    public void Asking_for_a_channel_the_packet_lacks_is_a_mistake_in_the_code()
    {
        Assert.Throws<KeyNotFoundException>(() => TelemetryStructure.SessionStart.Channel("route_id"));
    }

    [Fact]
    public void The_structure_file_names_the_header_and_each_packets_own_channels()
    {
        var text = TelemetryStructure.RenderFile();
        var file = JObject.Parse(text);

        Assert.Equal("rivaltower", TelemetryStructure.Id);
        Assert.Equal("rivaltower", (string?)file["id"]);
        Assert.Equal(1, (int)file["versions"]!["schema"]!);
        Assert.Equal(3, (int)file["versions"]!["data"]!);
        Assert.Equal(new[] { "packet_4cc", "packet_uid" }, file["header"]!["channels"]!.Values<string>());
        var packets = (JArray)file["packets"]!;
        Assert.Equal(new[] { "session_start", "session_update" }, packets.Select(p => (string?)p["id"]));
        Assert.Empty(packets[0]["channels"]!);
        Assert.Equal(new[]
        {
            "game_mode", "stage_shakedown", "route_id", "vehicle_class_id", "stage_current_time", "stage_progress",
            "stage_previous_split_time", "stage_result_status", "stage_result_time",
        }, packets[1]["channels"]!.Values<string>());
    }

    [Fact]
    public void The_structure_file_reads_the_same_on_every_machine()
    {
        var text = TelemetryStructure.RenderFile();

        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        Assert.EndsWith("}\n", text, StringComparison.Ordinal);
        Assert.StartsWith("{\n  \"versions\": {", text, StringComparison.Ordinal);
        Assert.Equal(text, TelemetryStructure.RenderFile());
    }

    private static (string, string, int) Describe(TelemetryChannel channel) => (channel.Name, channel.Type, channel.Offset);
}
