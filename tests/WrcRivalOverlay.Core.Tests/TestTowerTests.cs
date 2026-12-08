using WrcRivalOverlay.Core.Overlay;

namespace WrcRivalOverlay.Core.Tests;

public class TestTowerTests
{
    private static readonly TimeSpan Hold = TimeSpan.FromSeconds(15);

    private static IReadOnlyList<TestTowerStep> Steps() => TestTower.Sequence(OverlayAppearance.Default, Hold);

    [Fact]
    public void The_sequence_walks_a_stage_from_hidden_to_hidden()
    {
        Assert.Equal(
            new[]
            {
                OverlayPhase.Hidden, OverlayPhase.BeforeFirstSplit, OverlayPhase.Running, OverlayPhase.Running,
                OverlayPhase.Running, OverlayPhase.Finished, OverlayPhase.Hidden,
            },
            Steps().Select(s => s.State.Phase));
    }

    [Fact]
    public void With_the_standings_on_the_rally_standings_follow_the_finish()
    {
        var steps = TestTower.Sequence(OverlayAppearance.Default, Hold, standingsRows: 10);

        Assert.Equal(new[] { OverlayPhase.Finished, OverlayPhase.Standings, OverlayPhase.Hidden },
            steps.Skip(5).Select(s => s.State.Phase));
        var board = steps[6].State.Standings!;
        Assert.Single(board.Rows, r => r.IsDriver);
        Assert.Null(board.Rows[0].GapMs);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(10)]
    [InlineData(20)]
    public void The_standings_board_lists_the_standings_rows_with_the_Driver_set_apart_below(int standingsRows)
    {
        var board = TestTower.Sequence(OverlayAppearance.Default, Hold, standingsRows)
            .Single(s => s.State.Phase == OverlayPhase.Standings).State.Standings!;

        // The tallest board the real one can draw, so the test tower shows whether it fits.
        Assert.Equal(Enumerable.Range(1, standingsRows), board.Rows.Take(standingsRows).Select(r => r.Position));
        Assert.All(board.Rows.Take(standingsRows), r => Assert.False(r.IsDriver));
        var driver = board.Rows[^1];
        Assert.Equal(standingsRows + 1, board.Rows.Count);
        Assert.True(driver.IsDriver);
        Assert.True(driver.Position > standingsRows + 1);
        Assert.Equal(board.Rows.Select(r => r.TimeMs).OrderBy(t => t), board.Rows.Select(r => r.TimeMs));
        Assert.Equal(board.Rows.Select(r => r.Name).Distinct().Count(), board.Rows.Count);
    }

    private static IEnumerable<OverlayState> Shown() => Steps().Select(s => s.State).Where(s => s.Phase != OverlayPhase.Hidden);

    private static OverlayRow? Row(OverlayState state, string name) => state.Rows!.SingleOrDefault(r => r.Name == name);

    private static int DriverIndex(OverlayState state) => state.Rows!.ToList().FindIndex(r => r.IsDriver);

    [Fact]
    public void Every_state_is_marked_as_the_test_tower()
    {
        Assert.All(Steps(), s => Assert.Equal(OverlaySource.Test, s.State.Source));
    }

    [Fact]
    public void Split_seq_and_splits_done_rise_by_one_at_each_split_and_the_finish()
    {
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, Shown().Select(s => s.SplitSeq));
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, Shown().Select(s => s.Stage!.SplitsDone));
        Assert.All(Shown(), s => Assert.Equal(4, s.Stage!.SplitsTotal));
    }

    [Fact]
    public void Rows_are_in_rally_order_with_the_Driver_among_the_rivals()
    {
        foreach (var state in Shown())
        {
            var rows = state.Rows!;
            Assert.Single(rows, r => r.IsDriver);
            // A positive overall gap means the rival is ahead, so the order is by overall gap, largest first,
            // with the Driver's own row at zero.
            var gaps = rows.Select(r => r.IsDriver ? 0 : r.OverallGapMs!.Value).ToList();
            Assert.Equal(gaps.OrderByDescending(g => g), gaps);
            Assert.Equal(Enumerable.Range(rows[0].Position, rows.Count), rows.Select(r => r.Position));
        }
    }

    [Fact]
    public void A_rival_changes_sides_when_the_overall_gap_changes_sign()
    {
        var rebaneAboveDriver = Shown()
            .Select(s => s.Rows!.ToList().FindIndex(r => r.Name == "K. Rebane") < DriverIndex(s))
            .ToList();

        Assert.Equal(new[] { true, true, false, true, true }, rebaneAboveDriver);
    }

    [Fact]
    public void Stage_gaps_are_blank_before_the_first_split()
    {
        var before = Shown().First();

        Assert.All(before.Rows!.Where(r => !r.IsDriver), r => Assert.Null(r.StageGapMs));
        Assert.Null(before.Rows!.Single(r => r.IsDriver).StageTimeMs);
    }

    [Fact]
    public void One_rival_keeps_a_blank_stage_gap_until_the_finish()
    {
        Assert.Equal(new long?[] { null, null, null, null, -760 }, Shown().Select(s => Row(s, "M. Kask")!.StageGapMs));
    }

    [Fact]
    public void A_late_rival_joins_at_the_second_split()
    {
        Assert.Equal(new[] { false, false, true, true, true }, Shown().Select(s => Row(s, "A. Tamm") != null));
    }

    [Fact]
    public void The_position_line_holds_then_goes_up_then_down_then_holds()
    {
        var moves = Shown().Select(s => Math.Sign(s.PositionLine!.Position - s.PositionLine.GoingIn!.Value));

        Assert.Equal(new[] { 0, 0, -1, 1, 0 }, moves);
    }

    [Fact]
    public void The_finish_stays_for_the_result_hold()
    {
        var steps = TestTower.Sequence(OverlayAppearance.Default, TimeSpan.FromSeconds(42));

        Assert.Equal(TimeSpan.FromSeconds(42), steps.Single(s => s.State.Phase == OverlayPhase.Finished).Duration);
        Assert.All(steps.Where(s => s.State.Phase != OverlayPhase.Finished), s => Assert.True(s.Duration > TimeSpan.Zero));
    }

    [Fact]
    public async Task Running_publishes_each_state_after_the_previous_one_has_had_its_time_then_starts_again()
    {
        var clock = new FakeClock();
        var start = clock.UtcNow;
        var published = new List<(OverlayPhase Phase, TimeSpan At)>();
        using var stop = new CancellationTokenSource();
        var tower = new TestTower(clock, () => OverlayAppearance.Default, () => Hold);

        var run = tower.RunAsync(state =>
        {
            published.Add((state.Phase, clock.UtcNow - start));
            if (published.Count == 9)
                stop.Cancel();
        }, stop.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        // 3 s hidden, 4 s per split, 15 s hold, 3 s hidden, then the next pass.
        Assert.Equal(
            new[]
            {
                (OverlayPhase.Hidden, 0), (OverlayPhase.BeforeFirstSplit, 3), (OverlayPhase.Running, 7),
                (OverlayPhase.Running, 11), (OverlayPhase.Running, 15), (OverlayPhase.Finished, 19),
                (OverlayPhase.Hidden, 34), (OverlayPhase.Hidden, 37), (OverlayPhase.BeforeFirstSplit, 40),
            },
            published.Select(p => (p.Phase, (int)p.At.TotalSeconds)));
    }

    [Fact]
    public async Task Appearance_changes_show_in_the_next_state()
    {
        var clock = new FakeClock();
        var appearance = OverlayAppearance.Default;
        var moved = new OverlayAppearance(OverlayCorner.BottomLeft, 80, 120, 1.5, "#00ff00", "#ff0000", "#ffffff", 0.5);
        var corners = new List<OverlayCorner?>();
        using var stop = new CancellationTokenSource();
        var tower = new TestTower(clock, () => appearance, () => Hold);

        var run = tower.RunAsync(state =>
        {
            corners.Add(state.Appearance?.Corner);
            if (corners.Count == 2)
                appearance = moved;
            if (corners.Count == 3)
                stop.Cancel();
        }, stop.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(new OverlayCorner?[] { null, OverlayCorner.TopRight, OverlayCorner.BottomLeft }, corners);
    }

    [Fact]
    public async Task Turning_the_standings_on_during_a_pass_shows_the_board_on_that_pass()
    {
        var clock = new FakeClock();
        int? standingsRows = null;
        var phases = new List<OverlayPhase>();
        using var stop = new CancellationTokenSource();
        var tower = new TestTower(clock, () => OverlayAppearance.Default, () => Hold, () => standingsRows);

        var run = tower.RunAsync(state =>
        {
            phases.Add(state.Phase);
            if (state.Phase == OverlayPhase.Running)
                standingsRows = 12;
            if (phases.Count == 8)
                stop.Cancel();
        }, stop.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(OverlayPhase.Standings, phases[6]);
    }

    [Fact]
    public async Task Turning_the_standings_off_at_the_board_moves_on_to_the_next_pass()
    {
        var clock = new FakeClock();
        int? standingsRows = 10;
        var phases = new List<OverlayPhase>();
        using var stop = new CancellationTokenSource();
        var tower = new TestTower(clock, () => OverlayAppearance.Default, () => Hold, () => standingsRows);

        var run = tower.RunAsync(state =>
        {
            phases.Add(state.Phase);
            if (state.Phase == OverlayPhase.Standings)
                standingsRows = null;
            if (phases.Count == 9)
                stop.Cancel();
        }, stop.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        // The pass's closing pause goes with the board, and the next pass opens with its own.
        Assert.Equal(new[] { OverlayPhase.Standings, OverlayPhase.Hidden, OverlayPhase.BeforeFirstSplit }, phases.Skip(6));
    }
}
