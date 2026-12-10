using System.Globalization;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Stages;
using WrcRivalOverlay.Core.Telemetry;
using WrcRivalOverlay.Core.Tower;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>
/// The whole Rally Scandia recording driven through the tower once, with RaceNet answering as it did before the
/// Driver's first stage: the rally open and the Driver on no board. Every stage after SS1 then depends on the tower
/// carrying the Driver's own result forward, as it must while RaceNet is slow to list it.
/// </summary>
public class ScandiaDrive
{
    public static readonly double[] StageStarts = { 152.383, 739.616, 1238.665, 1848.935, 2374.165, 3105.048 };

    public ScandiaDrive()
        : this(Recording.Scandia, 1)
    {
    }

    /// <param name="samples">The samples from the first one of <paramref name="firstStage"/> on.</param>
    /// <param name="firstStage">The stage the samples start at, 1 to 6. RaceNet answers as it did before that stage.</param>
    /// <param name="ticksAfter">How many more once-a-second ticks the tower gets after the last sample.</param>
    protected ScandiaDrive(IEnumerable<RecordedSample> samples, int firstStage, int ticksAfter = 0)
    {
        Clock = new FakeClock();
        Transport = new FakeTransport(Clock);
        LiveScandia.Before(Transport, firstStage);
        var client = new RaceNetClient(Transport, new FakeTokens(), Clock);
        Tower = new RivalTower(client, new StageIdentifier(client), Clock, () => new TowerSettings(), "Driver");

        var start = Clock.UtcNow;
        var seconds = 0.0;
        Tower.StateChanged += state => States.Add((seconds, state));
        var nextStage = firstStage - 1;
        foreach (var recorded in samples)
        {
            // SimHub records nothing while the game sits in menus, so the drive ticks the tower once a second
            // through gaps, as the plugin and the replay host do.
            var due = start + TimeSpan.FromSeconds(recorded.RecordingSeconds);
            while (Clock.UtcNow < due)
            {
                Clock.Advance(Min(due - Clock.UtcNow, TimeSpan.FromSeconds(1)));
                seconds = (Clock.UtcNow - start).TotalSeconds;
                if (Clock.UtcNow < due)
                    Tower.Refresh();
            }
            seconds = recorded.RecordingSeconds;
            if (nextStage < StageStarts.Length && seconds >= StageStarts[nextStage])
            {
                RequestsBeforeStage.Add(Transport.Sent.Count);
                nextStage++;
            }
            Tower.Push(recorded.Sample);
        }
        for (var i = 0; i < ticksAfter; i++)
        {
            Clock.Advance(TimeSpan.FromSeconds(1));
            seconds = (Clock.UtcNow - start).TotalSeconds;
            Tower.Refresh();
        }
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    internal FakeClock Clock { get; }

    internal FakeTransport Transport { get; }

    public RivalTower Tower { get; }

    /// <summary>Every state published, with the recording time of the sample that caused it.</summary>
    public List<(double Seconds, OverlayState State)> States { get; } = new();

    /// <summary>How many RaceNet requests had been sent when each stage's first sample arrived, from the first stage driven.</summary>
    public List<int> RequestsBeforeStage { get; } = new();
}

public class RivalTowerScandiaTests : IClassFixture<ScandiaDrive>
{
    private readonly ScandiaDrive _drive;

    public RivalTowerScandiaTests(ScandiaDrive drive)
    {
        _drive = drive;
    }

    private static readonly string[] Labels = ScandiaExpected.Labels;

    /// <summary>The last state the tower showed at split k of a stage, k = N being the finish.</summary>
    private OverlayState ShownAt(int stage, int k) =>
        _drive.States.Last(s => s.State.Stage?.Label == Labels[stage - 1] && s.State.Stage.SplitsDone == k).State;

    [Fact]
    public void SS3_at_the_third_split()
    {
        // Worked out by hand from ss2-board-overall, ss3-board-stage, ss3-board-overall and the SS3 splits files.
        // The Driver is 193.090 in after 64.545 + 64.187 + 64.358. Rival07 was 193.321 there and 3.982 ahead going in.
        var state = ShownAt(3, 3);

        Assert.Equal(OverlayPhase.Running, state.Phase);
        Assert.Equal(8, state.Stage!.SplitsTotal);
        Assert.Equal(new[]
        {
            "P2 Rival07 -231 3751", "P3 Rival19 902 2811", "P4 Driver 193090",
            "P5 Rival16 -787 -18788", "P6 Rival04 -100628 -125464",
        }, Describe(state.Rows!));
        Assert.Equal(4, state.PositionLine!.Position);
        Assert.Equal(4, state.PositionLine.GoingIn);
    }

    [Fact]
    public void SS4_at_the_third_split()
    {
        // The Driver is 262.441 in. Going in 22:46.108, 4th. The projection puts the Driver past Rival12 into 3rd.
        var state = ShownAt(4, 3);

        Assert.Equal(4, state.Stage!.SplitsTotal);
        Assert.Equal(new[]
        {
            "P2 Rival07 5317 16727", "P3 Rival19 1121 8917", "P4 Driver 262441",
            "P5 Rival10 -189 -44341", "P6 Rival11 -7836 -53338",
        }, Describe(state.Rows!));
        Assert.Equal(3, state.PositionLine!.Position);
        Assert.Equal(4, state.PositionLine.GoingIn);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Every_split_matches_the_gaps_worked_out_from_the_fixtures(int stage)
    {
        var expected = new ScandiaExpected(stage);

        for (var k = 0; k <= expected.SplitsTotal; k++)
        {
            var state = ShownAt(stage, k);
            Assert.Equal(k == 0 ? OverlayPhase.BeforeFirstSplit : k == expected.SplitsTotal ? OverlayPhase.Finished : OverlayPhase.Running, state.Phase);
            Assert.Equal(expected.SplitsTotal, state.Stage!.SplitsTotal);
            Assert.Equal(expected.Rows(k), Describe(state.Rows!));
            Assert.Equal(expected.PositionLine(k), state.PositionLine == null ? "none" : $"P{state.PositionLine.Position} from {state.PositionLine.GoingIn?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        }
    }

    [Fact]
    public void SplitSeq_rises_by_one_at_every_split_and_at_every_finish()
    {
        var shown = _drive.States.Where(s => s.State.Phase != OverlayPhase.Hidden).Select(s => s.State).ToList();
        var seqs = shown.Select(s => s.SplitSeq).Distinct().ToList();

        // SS1's tower appears before the first split, so every split and finish after it is counted: 8 + 4 + 8 + 4 + 8 + 4.
        Assert.Equal(Enumerable.Range(0, 37), seqs);
        foreach (var pair in shown.Zip(shown.Skip(1)))
        {
            if (pair.First.Stage!.Label == pair.Second.Stage!.Label)
                Assert.Equal(pair.Second.Stage.SplitsDone - pair.First.Stage.SplitsDone, pair.Second.SplitSeq - pair.First.SplitSeq);
        }
    }

    [Fact]
    public void The_shakedown_publishes_nothing_but_hidden()
    {
        Assert.All(_drive.States.Where(s => s.Seconds < ScandiaDrive.StageStarts[0]), s => Assert.Equal(OverlayPhase.Hidden, s.State.Phase));
    }

    [Fact]
    public void Between_stages_the_tower_hides_once_the_result_hold_is_over()
    {
        // Finish samples in the recording, from stage_result_status turning 1.
        var finishes = new[] { 668.4489, 1141.5988, 1796.3145, 2198.6309, 2933.7818, 3364.6149 };
        for (var i = 0; i < 6; i++)
        {
            var finish = _drive.States.First(s => s.State.Phase == OverlayPhase.Finished && s.State.Stage!.Label == Labels[i]).Seconds;
            Assert.InRange(finish, finishes[i], finishes[i] + 0.001);
            var next = i + 1 < 6 ? ScandiaDrive.StageStarts[i + 1] : double.MaxValue;
            var after = _drive.States.Where(s => s.Seconds >= finish && s.Seconds < next).ToList();

            var hidden = after.First(s => s.State.Phase == OverlayPhase.Hidden);
            Assert.InRange(hidden.Seconds, finish + 15, finish + 16);
            Assert.All(after.SkipWhile(s => s.State.Phase != OverlayPhase.Hidden), s => Assert.Equal(OverlayPhase.Hidden, s.State.Phase));
        }
    }

    [Fact]
    public void Rival_splits_for_the_next_stage_are_fetched_after_the_finish_not_at_its_start()
    {
        for (var stage = 2; stage <= 6; stage++)
        {
            var leaderboard = LiveScandia.Leaderboards[stage - 1];
            var sent = _drive.Transport.Sent.Select(r => r.Path).ToList();
            var before = sent.Take(_drive.RequestsBeforeStage[stage - 1]).Count(p => p.Contains($"LeaderboardId={leaderboard}&"));
            var after = sent.Skip(_drive.RequestsBeforeStage[stage - 1]).Count(p => p.Contains($"LeaderboardId={leaderboard}&"));

            Assert.Equal(4, before);
            Assert.Equal(0, after);
        }
    }

    [Fact]
    public void The_status_line_names_the_last_stage_and_its_rivals()
    {
        var status = _drive.Tower.Status;

        Assert.Equal(TowerStatusKind.Matched, status.Kind);
        Assert.Equal("SS6 Bergsøytjønn", status.Match!.Label);
        Assert.Equal("Club 02", status.Match.ClubName);
        Assert.Equal(4, status.Rivals.Count);
    }

    internal static string[] Describe(IEnumerable<OverlayRow> rows) =>
        rows.Select(r => r.IsDriver
            ? $"P{r.Position} {r.Name} {r.StageTimeMs?.ToString(CultureInfo.InvariantCulture) ?? "-"}"
            : $"P{r.Position} {r.Name} {r.StageGapMs?.ToString(CultureInfo.InvariantCulture) ?? "-"} {r.OverallGapMs}").ToArray();
}
