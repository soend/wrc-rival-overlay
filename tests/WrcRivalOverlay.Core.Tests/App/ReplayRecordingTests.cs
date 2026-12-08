using WrcRivalOverlay.Replay;

namespace WrcRivalOverlay.Core.Tests.App;

/// <summary>The replay host tells a telemetry save from a CSV recording by its content.</summary>
public sealed class ReplayRecordingTests : IDisposable
{
    private static readonly string Scandia = Path.Combine(Fixtures.RepoRoot, "fixtures", "rally-scandia-2026-10");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wrc-replay-recording-" + Guid.NewGuid().ToString("N"));

    public ReplayRecordingTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void A_CSV_recording_reads_as_before()
    {
        var first = ReplayRecording.Read(Path.Combine(Scandia, "recording", "samples.csv.gz")).First();

        Assert.Equal(426_607, first.Sample.PacketUid);
    }

    [Fact]
    public void A_telemetry_save_reads_through_the_decoder_and_the_assembler()
    {
        var first = ReplayRecording.Read(ScandiaTelemetryDrive.Save).First();

        Assert.Equal(1848.936, first.RecordingSeconds);
        Assert.Equal(96, first.Sample.RouteId);
        Assert.NotNull(first.Sample.SessionStartUid);
    }

    [Fact]
    public void A_save_named_like_a_CSV_still_reads_as_a_save()
    {
        var path = Path.Combine(_folder, "samples.csv");
        File.WriteAllText(path, "# rivaltower v1\n12 736573730c00000000000000\n");

        Assert.Empty(ReplayRecording.Read(path));
    }

    [Fact]
    public void A_save_of_another_version_stops_the_replay_before_it_serves()
    {
        var path = Path.Combine(_folder, "telemetry.txt");
        File.WriteAllText(path, "# rivaltower v2\n");
        var options = new ReplayOptions(path, Path.Combine(Scandia, "racenet")) { Port = 0 };

        var e = Assert.Throws<InvalidDataException>(() => ReplaySession.Start(options));

        Assert.Contains("version v2", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_telemetry_save_replays_through_the_host()
    {
        var options = new ReplayOptions(ScandiaTelemetryDrive.Save, Path.Combine(Scandia, "racenet")) { Port = 0, FromStage = 4 };

        using var replay = ReplaySession.Start(options);

        Assert.NotEqual(0, replay.Port);
    }
}
