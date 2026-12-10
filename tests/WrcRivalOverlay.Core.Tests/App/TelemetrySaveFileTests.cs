using System.IO.Compression;
using System.Text;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public sealed class TelemetrySaveFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wrc-telemetry-save-" + Guid.NewGuid().ToString("N"));

    public TelemetrySaveFileTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private static readonly byte[] First = [0x73, 0x65, 0x73, 0x73, 0x6b, 0x82, 0x06, 0, 0, 0, 0, 0];
    private static readonly byte[] Second = [0x73, 0x65, 0x73, 0x75, 0xAB, 0xCD, 0xEF, 0x00];

    private static string Write(params (long Ms, byte[] Bytes)[] packets)
    {
        var text = new StringWriter();
        using (var writer = new TelemetrySaveWriter(text))
        {
            foreach (var (ms, bytes) in packets)
                writer.Write(ms, bytes);
        }
        return text.ToString();
    }

    [Fact]
    public void The_writer_puts_the_version_first_then_one_line_per_packet()
    {
        var text = Write((0, First), (17, Second));

        Assert.Equal("# rivaltower v1\n0 736573736b82060000000000\n17 73657375abcdef00\n", text);
    }

    [Fact]
    public void What_the_writer_writes_the_reader_reads_back()
    {
        var text = Write((0, First), (17, Second), (3_600_000, Second));

        var packets = TelemetrySaveFile.Read(new StringReader(text)).ToList();

        Assert.Equal(new long[] { 0, 17, 3_600_000 }, packets.Select(p => p.Milliseconds));
        Assert.Equal(First, packets[0].Bytes);
        Assert.Equal(Second, packets[1].Bytes);
        Assert.Equal(Second, packets[2].Bytes);
    }

    [Fact]
    public void An_empty_datagram_is_written_as_a_time_alone_and_reads_back_as_an_empty_packet()
    {
        var text = Write((5, []), (6, Second));

        var packets = TelemetrySaveFile.Read(new StringReader(text)).ToList();

        Assert.Equal("# rivaltower v1\n5 \n6 73657375abcdef00\n", text);
        Assert.Empty(packets[0].Bytes);
        Assert.Equal(5, packets[0].Milliseconds);
        Assert.Equal(Second, packets[1].Bytes);
    }

    [Fact]
    public void The_reader_takes_Windows_line_ends_blank_lines_and_capital_hex()
    {
        var packets = TelemetrySaveFile.Read(new StringReader("# rivaltower v1\r\n5 73657375ABCDEF00\r\n\r\n")).ToList();

        Assert.Equal(Second, Assert.Single(packets).Bytes);
    }

    [Fact]
    public void A_file_reads_back_as_plain_text_and_as_gz()
    {
        var text = Write((0, First), (17, Second));
        var plain = Path.Combine(_folder, "save.txt");
        File.WriteAllText(plain, text, new UTF8Encoding(false));
        var gz = Path.Combine(_folder, "save.txt.gz");
        using (var file = File.Create(gz))
        using (var zip = new GZipStream(file, CompressionLevel.Optimal))
            zip.Write(Encoding.UTF8.GetBytes(text));

        foreach (var path in new[] { plain, gz })
        {
            var packets = TelemetrySaveFile.ReadFile(path).ToList();
            Assert.Equal(new long[] { 0, 17 }, packets.Select(p => p.Milliseconds));
            Assert.Equal(Second, packets[1].Bytes);
            Assert.True(TelemetrySaveFile.IsSave(path));
        }
    }

    [Fact]
    public void A_gz_file_is_found_by_its_content_not_its_name()
    {
        var path = Path.Combine(_folder, "save.txt");
        using (var file = File.Create(path))
        using (var zip = new GZipStream(file, CompressionLevel.Optimal))
            zip.Write(Encoding.UTF8.GetBytes(Write((4, Second))));

        Assert.Equal(4, Assert.Single(TelemetrySaveFile.ReadFile(path)).Milliseconds);
    }

    [Fact]
    public void Another_version_is_refused_with_a_clear_reason_before_any_packet_is_read()
    {
        var e = Assert.Throws<InvalidDataException>(() => TelemetrySaveFile.Read(new StringReader("# rivaltower v2\n0 7365\n")));

        Assert.Equal("This telemetry save is version v2. This version of the app reads v1 only.", e.Message);
    }

    [Fact]
    public void A_file_of_another_version_is_refused_when_it_is_opened()
    {
        var path = Path.Combine(_folder, "save.txt");
        File.WriteAllText(path, "# rivaltower v2\n");

        Assert.True(TelemetrySaveFile.IsSave(path));
        Assert.Throws<InvalidDataException>(() => TelemetrySaveFile.ReadFile(path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("recording_seconds,packet_uid\n")]
    [InlineData("# something else\n")]
    public void Text_that_is_not_a_telemetry_save_is_refused(string text)
    {
        var e = Assert.Throws<InvalidDataException>(() => TelemetrySaveFile.Read(new StringReader(text)));

        Assert.Equal("This is not a telemetry save. Its first line is not \"# rivaltower v1\".", e.Message);
    }

    [Fact]
    public void A_CSV_recording_is_not_a_save()
    {
        var path = Path.Combine(_folder, "samples.csv");
        File.WriteAllText(path, "recording_seconds,packet_uid\n0.0,12\n");

        Assert.False(TelemetrySaveFile.IsSave(path));
    }

    [Theory]
    [InlineData("12")]
    [InlineData("x 7365")]
    [InlineData("-1 7365")]
    [InlineData("12 736")]
    [InlineData("12 73zz")]
    [InlineData("12  7365")]
    public void A_damaged_line_is_refused_with_its_line_number(string line)
    {
        var packets = TelemetrySaveFile.Read(new StringReader("# rivaltower v1\n0 7365\n" + line + "\n"));

        var e = Assert.Throws<InvalidDataException>(() => packets.ToList());

        Assert.StartsWith("Line 3 of the telemetry save is not a time and a packet in hex: ", e.Message, StringComparison.Ordinal);
    }
}
