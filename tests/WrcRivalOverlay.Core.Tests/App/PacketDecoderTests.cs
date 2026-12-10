using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public class PacketDecoderTests
{
    // An update packet built by hand: every channel holds a value that shows if a byte lands in the wrong place.
    private static byte[] Update(string code = "sesu") =>
    [
        .. System.Text.Encoding.ASCII.GetBytes(code),
        0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01, // packet_uid 0x0102030405060708
        0x07,                                           // game_mode 7, clubs
        0x01,                                           // stage_shakedown true
        0x59, 0x00,                                     // route_id 89
        0x15, 0x00,                                     // vehicle_class_id 21
        0x00, 0x00, 0x48, 0x41,                         // stage_current_time 12.5
        0x00, 0x00, 0x80, 0x3e,                         // stage_progress 0.25
        0x00, 0x00, 0x56, 0x42,                         // stage_previous_split_time 53.5
        0x03,                                           // stage_result_status 3, terminal damage
        0x00, 0x40, 0x80, 0x43,                         // stage_result_time 256.5
    ];

    private static byte[] Start(string code = "sess") =>
    [
        .. System.Text.Encoding.ASCII.GetBytes(code),
        0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x80, // packet_uid 2^63 + 5, above what a long holds
    ];

    [Fact]
    public void An_update_packet_gives_every_channel_its_value()
    {
        var result = PacketDecoder.Decode(Update());

        Assert.Null(result.Rejection);
        var packet = result.Packet!;
        Assert.Equal(PacketKind.SessionUpdate, packet.Kind);
        Assert.Equal(0x0102030405060708UL, packet.PacketUid);
        Assert.Equal(7, packet.GameMode);
        Assert.True(packet.StageShakedown);
        Assert.Equal(89, packet.RouteId);
        Assert.Equal(21, packet.VehicleClassId);
        Assert.Equal(12.5f, packet.StageCurrentTime);
        Assert.Equal(0.25f, packet.StageProgress);
        Assert.Equal(53.5f, packet.StagePreviousSplitTime);
        Assert.Equal(3, packet.StageResultStatus);
        Assert.Equal(256.5f, packet.StageResultTime);
    }

    [Fact]
    public void Floats_keep_the_values_the_game_sent()
    {
        var bytes = Update();
        // -0.0006, the progress before the start line, and 140.307, a stage time.
        new byte[] { 0x52, 0x49, 0x1d, 0xba }.CopyTo(bytes, 22);
        new byte[] { 0x98, 0x4e, 0x0c, 0x43 }.CopyTo(bytes, 31);

        var packet = PacketDecoder.Decode(bytes).Packet!;

        Assert.Equal(-0.0006f, packet.StageProgress);
        Assert.Equal(140.307f, packet.StageResultTime);
    }

    [Fact]
    public void A_shakedown_byte_of_zero_is_false_and_any_other_is_true()
    {
        var bytes = Update();
        bytes[13] = 0;
        Assert.False(PacketDecoder.Decode(bytes).Packet!.StageShakedown);
        bytes[13] = 2;
        Assert.True(PacketDecoder.Decode(bytes).Packet!.StageShakedown);
    }

    [Fact]
    public void A_start_packet_gives_its_packet_uid()
    {
        var result = PacketDecoder.Decode(Start());

        Assert.Null(result.Rejection);
        Assert.Equal(PacketKind.SessionStart, result.Packet!.Kind);
        Assert.Equal(0x8000000000000005UL, result.Packet.PacketUid);
    }

    [Theory]
    [InlineData("sesu")]
    [InlineData("SESU")]
    [InlineData("SeSu")]
    public void The_update_code_counts_in_either_case(string code)
    {
        Assert.Equal(PacketKind.SessionUpdate, PacketDecoder.Decode(Update(code)).Packet!.Kind);
    }

    [Theory]
    [InlineData("sess")]
    [InlineData("SESS")]
    public void The_start_code_counts_in_either_case(string code)
    {
        Assert.Equal(PacketKind.SessionStart, PacketDecoder.Decode(Start(code)).Packet!.Kind);
    }

    [Theory]
    [InlineData("sesp")]
    [InlineData("sese")]
    [InlineData("xyzw")]
    public void A_packet_with_another_code_is_rejected_as_unknown(string code)
    {
        var result = PacketDecoder.Decode(Start(code));

        Assert.Null(result.Packet);
        Assert.Equal(PacketRejection.UnknownCode, result.Rejection);
        Assert.Contains($"'{code}'", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_code_that_is_not_text_shows_as_hex_in_the_reason()
    {
        var bytes = Start();
        bytes[0] = 0x00;
        bytes[1] = 0xff;

        var result = PacketDecoder.Decode(bytes);

        Assert.Equal(PacketRejection.UnknownCode, result.Rejection);
        Assert.Contains("00ff7373", result.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(34)]
    [InlineData(36)]
    [InlineData(12)]
    public void An_update_of_the_wrong_length_is_rejected(int length)
    {
        var bytes = Update();
        Array.Resize(ref bytes, length);

        var result = PacketDecoder.Decode(bytes);

        Assert.Null(result.Packet);
        Assert.Equal(PacketRejection.WrongLength, result.Rejection);
        Assert.Contains($"{length} bytes", result.Reason, StringComparison.Ordinal);
        Assert.Contains("35", result.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(35)]
    public void A_start_of_the_wrong_length_is_rejected(int length)
    {
        var bytes = Start();
        Array.Resize(ref bytes, length);

        Assert.Equal(PacketRejection.WrongLength, PacketDecoder.Decode(bytes).Rejection);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void A_packet_too_short_for_a_code_is_rejected_for_its_length(int length)
    {
        var result = PacketDecoder.Decode(new byte[length]);

        Assert.Null(result.Packet);
        Assert.Equal(PacketRejection.WrongLength, result.Rejection);
    }
}
