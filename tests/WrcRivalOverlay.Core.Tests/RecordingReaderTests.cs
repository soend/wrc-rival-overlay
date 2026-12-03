using WrcRivalOverlay.Core.Telemetry;

namespace WrcRivalOverlay.Core.Tests;

public class RecordingReaderTests
{
    [Fact]
    public void Reads_every_sample_of_the_Scandia_recording()
    {
        var samples = Recording.Scandia;

        Assert.Equal(168_983, samples.Count);
        Assert.Equal(13_347, samples.Zip(samples.Skip(1)).Count(p => p.First.Sample.PacketUid == p.Second.Sample.PacketUid));
    }

    [Fact]
    public void Reads_the_channels_of_the_first_sample()
    {
        var first = Recording.Scandia[0];

        Assert.Equal(0.0, first.RecordingSeconds);
        var s = first.Sample;
        Assert.Equal(426_603, s.SessionStartUid);
        Assert.Equal(426_607, s.PacketUid);
        Assert.Equal(7, s.GameMode);
        Assert.True(s.Shakedown);
        Assert.Equal(89, s.RouteId);
        Assert.Equal(21, s.VehicleClassId);
        Assert.Equal(0.0, s.StageCurrentTime);
        Assert.Equal(-0.0001639729, s.StageProgress);
        Assert.Equal(53.354, s.StagePreviousSplitTime);
        Assert.Equal(0, s.StageResultStatus);
        Assert.Equal(0.0, s.StageResultTime);
    }

    [Fact]
    public void Reads_columns_by_name_and_leaves_blank_session_ids_null()
    {
        const string csv = """
            packet_uid,stage_progress,session_start_uid,game_mode,stage_shakedown,route_id,vehicle_class_id,stage_current_time,stage_previous_split_time,stage_result_status,stage_result_time,recording_seconds
            12,0.5,,7,0,95,21,10.25,9.5,1,331.073,2.5
            """;

        var sample = RecordingReader.Read(new StringReader(csv)).Single();

        Assert.Equal(2.5, sample.RecordingSeconds);
        Assert.Null(sample.Sample.SessionStartUid);
        Assert.Equal(12, sample.Sample.PacketUid);
        Assert.Equal(0.5, sample.Sample.StageProgress);
        Assert.False(sample.Sample.Shakedown);
        Assert.Equal(1, sample.Sample.StageResultStatus);
        Assert.Equal(331.073, sample.Sample.StageResultTime);
    }
}

/// <summary>The Rally Scandia recording, read once for the whole test run.</summary>
internal static class Recording
{
    private static readonly Lazy<IReadOnlyList<RecordedSample>> Samples = new(() =>
        RecordingReader.ReadFile(Path.Combine(Fixtures.RepoRoot, "fixtures", "rally-scandia-2026-10", "recording", "samples.csv.gz")).ToList());

    public static IReadOnlyList<RecordedSample> Scandia => Samples.Value;
}
