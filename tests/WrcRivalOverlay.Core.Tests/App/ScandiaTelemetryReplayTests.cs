using System.Globalization;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.Telemetry;
using WrcRivalOverlay.Core.Tower;
using WrcRivalOverlay.Replay;

namespace WrcRivalOverlay.Core.Tests.App;

/// <summary>
/// Rally Scandia's SS4 as the app would have received it, from the telemetry save made out of the SimHub recording.
/// The packets go through the replay host's reader, the decoder and the assembler into the tower, with RaceNet
/// answering as it did before SS4.
/// </summary>
public sealed class ScandiaTelemetryDrive : ScandiaDrive
{
    public static readonly string Save =
        Path.Combine(Fixtures.RepoRoot, "fixtures", "rally-scandia-2026-10", "recording", "telemetry.txt.gz");

    public ScandiaTelemetryDrive()
        // The save ends 11 seconds after the finish, before the result hold does. The app refreshes the tower once a
        // second after the packets stop, as the drive's ticks do.
        : base(ReplayRecording.Read(Save), Stage, ticksAfter: 30)
    {
    }

    public const int Stage = 4;
}

public class ScandiaTelemetryReplayTests : IClassFixture<ScandiaTelemetryDrive>
{
    private const int Stage = ScandiaTelemetryDrive.Stage;
    private static readonly string Label = ScandiaExpected.Labels[Stage - 1];
    private readonly ScandiaTelemetryDrive _drive;

    public ScandiaTelemetryReplayTests(ScandiaTelemetryDrive drive)
    {
        _drive = drive;
    }

    private OverlayState ShownAt(int k) =>
        _drive.States.Last(s => s.State.Stage?.Label == Label && s.State.Stage.SplitsDone == k).State;

    [Fact]
    public void The_save_holds_the_recordings_samples_for_the_stage_as_float32()
    {
        var end = ScandiaDrive.StageStarts[Stage];
        var recorded = Recording.Scandia
            .Where(r => r.RecordingSeconds >= ScandiaDrive.StageStarts[Stage - 1] && r.RecordingSeconds < end)
            .ToList();
        var unique = recorded.Where((r, i) => i == 0 || r.Sample.PacketUid != recorded[i - 1].Sample.PacketUid).ToList();

        var saved = ReplayRecording.Read(ScandiaTelemetryDrive.Save).ToList();

        Assert.Equal(unique.Count, saved.Count);
        for (var i = 0; i < saved.Count; i++)
        {
            var want = unique[i];
            var got = saved[i];
            Assert.InRange(got.RecordingSeconds - want.RecordingSeconds, -0.001, 0.001);
            Assert.Equal(Describe(want.Sample), Describe(got.Sample));
        }
    }

    [Fact]
    public void Every_packet_in_the_save_decodes()
    {
        var packets = TelemetrySaveFile.ReadFile(ScandiaTelemetryDrive.Save).ToList();

        Assert.All(packets, p => Assert.Null(PacketDecoder.Decode(p.Bytes).Rejection));
        Assert.Equal(1, packets.Count(p => PacketDecoder.Decode(p.Bytes).Packet!.Kind == PacketKind.SessionStart));
    }

    [Fact]
    public void The_tower_appears_before_the_first_split()
    {
        var first = _drive.States.First(s => s.State.Phase != OverlayPhase.Hidden).State;

        Assert.Equal(OverlayPhase.BeforeFirstSplit, first.Phase);
        Assert.Equal(Label, first.Stage!.Label);
    }

    [Fact]
    public void At_the_third_split_the_rows_are_the_ones_worked_out_by_hand()
    {
        // The same rows RivalTowerScandiaTests.SS4_at_the_third_split checks from the SimHub recording.
        var state = ShownAt(3);

        Assert.Equal(4, state.Stage!.SplitsTotal);
        Assert.Equal(new[]
        {
            "P2 Rival07 5317 16727", "P3 Rival19 1121 8917", "P4 Driver 262441",
            "P5 Rival10 -189 -44341", "P6 Rival11 -7836 -53338",
        }, RivalTowerScandiaTests.Describe(state.Rows!));
        Assert.Equal(3, state.PositionLine!.Position);
        Assert.Equal(4, state.PositionLine.GoingIn);
    }

    [Fact]
    public void Every_split_matches_the_gaps_worked_out_from_the_fixtures()
    {
        var expected = new ScandiaExpected(Stage);

        for (var k = 0; k <= expected.SplitsTotal; k++)
        {
            var state = ShownAt(k);
            Assert.Equal(k == 0 ? OverlayPhase.BeforeFirstSplit : k == expected.SplitsTotal ? OverlayPhase.Finished : OverlayPhase.Running, state.Phase);
            Assert.Equal(expected.Rows(k), RivalTowerScandiaTests.Describe(state.Rows!));
            Assert.Equal(expected.PositionLine(k), state.PositionLine == null ? "none" : $"P{state.PositionLine.Position} from {state.PositionLine.GoingIn?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        }
    }

    [Fact]
    public void The_result_shows_at_the_finish_and_the_tower_hides_once_the_hold_is_over()
    {
        // The finish sample in the recording, from stage_result_status turning 1.
        const double finishSample = 2198.6309;
        var finish = _drive.States.First(s => s.State.Phase == OverlayPhase.Finished).Seconds;
        Assert.InRange(finish, finishSample, finishSample + 0.002);

        var after = _drive.States.Where(s => s.Seconds >= finish).ToList();
        var hidden = after.First(s => s.State.Phase == OverlayPhase.Hidden);
        Assert.InRange(hidden.Seconds, finish + 15, finish + 16);
        Assert.All(after.SkipWhile(s => s.State.Phase != OverlayPhase.Hidden), s => Assert.Equal(OverlayPhase.Hidden, s.State.Phase));
    }

    [Fact]
    public void The_status_line_names_the_stage_and_its_rivals()
    {
        var status = _drive.Tower.Status;

        Assert.Equal(TowerStatusKind.Matched, status.Kind);
        Assert.Equal(Label, status.Match!.Label);
        Assert.Equal("Club 02", status.Match.ClubName);
        Assert.Equal(4, status.Rivals.Count);
    }

    /// <summary>Every channel, with the recording's doubles narrowed to the float32 the game sent.</summary>
    private static string Describe(TelemetrySample s) => string.Join(" ",
        s.SessionStartUid, s.PacketUid, s.GameMode, s.Shakedown, s.RouteId, s.VehicleClassId, (float)s.StageCurrentTime,
        (float)s.StageProgress, (float)s.StagePreviousSplitTime, s.StageResultStatus, (float)s.StageResultTime);
}
