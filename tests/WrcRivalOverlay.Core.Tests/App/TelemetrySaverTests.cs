using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public sealed class TelemetrySaverTests : IDisposable
{
    private static readonly byte[] Start = [0x73, 0x65, 0x73, 0x73, 1, 0, 0, 0, 0, 0, 0, 0];
    private static readonly byte[] Junk = [0x01, 0x02];

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wrc-telemetry-saver-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = new();
    private DateTime _now = new(2026, 12, 8, 18, 5, 9, DateTimeKind.Local);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    private TelemetrySaver Saver() => new(_folder, () => _now, _log.Add);

    private string[] Files() => Directory.Exists(_folder) ? Directory.GetFiles(_folder) : [];

    [Fact]
    public void While_off_nothing_is_written_and_no_file_is_made()
    {
        using (var saver = Saver())
            saver.Write(10, Start);

        Assert.Empty(Files());
    }

    [Fact]
    public void Every_datagram_is_saved_with_its_time_the_empty_and_the_unknown_ones_too()
    {
        using (var saver = Saver())
        {
            saver.On = true;
            saver.Write(10, Start);
            saver.Write(11, []);
            saver.Write(12, Junk);
        }

        var path = Assert.Single(Files());
        Assert.Equal("telemetry-2026-12-08-180509.txt", Path.GetFileName(path));
        var packets = TelemetrySaveFile.ReadFile(path).ToList();
        Assert.Equal(new long[] { 10, 11, 12 }, packets.Select(p => p.Milliseconds));
        Assert.Equal(Start, packets[0].Bytes);
        Assert.Empty(packets[1].Bytes);
        Assert.Equal(Junk, packets[2].Bytes);
    }

    [Fact]
    public void Turning_it_on_mid_run_starts_the_file_then()
    {
        using var saver = Saver();
        saver.Write(10, Start);
        _now = _now.AddMinutes(30);

        saver.On = true;
        saver.Write(1_800_010, Start);
        saver.On = false;

        var path = Assert.Single(Files());
        Assert.Equal("telemetry-2026-12-08-183509.txt", Path.GetFileName(path));
        Assert.Equal(new long[] { 1_800_010 }, TelemetrySaveFile.ReadFile(path).Select(p => p.Milliseconds));
    }

    [Fact]
    public void Off_and_on_again_in_one_run_carries_on_in_the_same_file()
    {
        using (var saver = Saver())
        {
            saver.On = true;
            saver.Write(1, Start);
            saver.On = false;
            saver.Write(2, Start);
            _now = _now.AddMinutes(1);
            saver.On = true;
            saver.Write(3, Start);
        }

        var path = Assert.Single(Files());
        Assert.Equal(new long[] { 1, 3 }, TelemetrySaveFile.ReadFile(path).Select(p => p.Milliseconds));
    }

    [Fact]
    public void Turning_it_off_leaves_a_whole_file_to_read()
    {
        using var saver = Saver();
        saver.On = true;
        saver.Write(1, Start);
        saver.Write(2, Start);

        saver.On = false;

        Assert.Equal(2, TelemetrySaveFile.ReadFile(Assert.Single(Files())).Count());
    }

    [Fact]
    public async Task Writes_from_another_thread_while_it_is_switched_land_whole()
    {
        using (var saver = Saver())
        {
            saver.On = true;
            saver.Write(0, Start);
            var writer = Task.Run(() =>
            {
                for (var i = 0; i < 2000; i++)
                    saver.Write(i, Start);
            });
            for (var i = 0; i < 50; i++)
                saver.On = i % 2 == 0;
            await writer;
        }

        // Every line reads back as a packet. How many landed depends on the switching.
        Assert.All(TelemetrySaveFile.ReadFile(Assert.Single(Files())), p => Assert.Equal(Start, p.Bytes));
    }

    [Fact]
    public void A_folder_that_cannot_be_written_turns_saving_off_with_one_log_line()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_folder)!);
        File.WriteAllText(_folder, "a file where the folder should be");
        try
        {
            using var saver = Saver();
            saver.On = true;
            saver.Write(1, Start);
            saver.Write(2, Start);

            Assert.StartsWith("Save telemetry: ", Assert.Single(_log), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(_folder);
        }
    }
}
