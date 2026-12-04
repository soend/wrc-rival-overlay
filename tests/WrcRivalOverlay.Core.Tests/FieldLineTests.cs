using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Rivals;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>Expected positions were worked out from the fixture boards and splits.</summary>
public class FieldLineTests
{
    private static Board Read(string file) => Board.Parse(Fixtures.Read(file));

    private static (StageComparison Comparison, long[] DriverSplits) Stage(int stage, long driverGoingInMs, Func<HeldSplits, HeldSplits>? adjust = null)
    {
        var stageResults = Read($"ss{stage}-board-stage.json");
        var held = new HeldSplits();
        foreach (var entry in stageResults.Entries.Where(e => e.WrcPlayerId != null))
            held.Add(entry.WrcPlayerId!, SplitsResponse.ParseSplitDurations(Fixtures.Read($"ss{stage}-splits-{entry.WrcPlayerId}.json")));
        var driverSplits = held.Get(Fixtures.DriverId)!.ToArray();
        var rivals = stage == 1
            ? RivalSelection.PickOnFirstStage(stageResults, Fixtures.DriverId, held, rivalsPerSide: 2)
            : RivalSelection.PickAfterPreviousStage(Read($"ss{stage - 1}-board-overall.json"), stageResults, Fixtures.DriverId, held, rivalsPerSide: 2);
        held = adjust?.Invoke(held) ?? held;
        return (new StageComparison(rivals, held, driverSplits.Length, driverGoingInMs), driverSplits);
    }

    [Fact]
    public void Before_the_first_split_the_line_shows_the_going_in_position()
    {
        var (comparison, _) = Stage(3, driverGoingInMs: 827_351);

        var line = Field.AfterStage(Read("ss2-board-overall.json"), Fixtures.DriverId).WithStageStandings(Read("ss3-board-overall.json")).Line(comparison);

        Assert.NotNull(line);
        Assert.Equal(4, line.Position);
        Assert.Equal(4, line.GoingIn);
    }

    [Fact]
    public void After_a_split_the_position_comes_from_the_projected_rally_total()
    {
        var (comparison, splits) = Stage(3, driverGoingInMs: 827_351);
        var goingIn = Read("ss2-board-overall.json");
        var standings = Read("ss3-board-overall.json");

        // The tower has Rival07 and Rival19 ahead. The median of the rivals' stage times scaled by the Driver's pace
        // is 578,293 ms, a total of 1,405,644 ms, behind Rival12 too.
        comparison.SplitCrossed(splits[0]);
        var line = Field.AfterStage(goingIn, Fixtures.DriverId).WithStageStandings(standings).Line(comparison)!;
        Assert.Equal(4, line.Position);
        Assert.Equal(4, line.GoingIn);

        // Projected 531,241 ms, a total of 1,358,592 ms, still behind Rival12. The Driver's own SS3 entry,
        // 1,366,108 ms, does not count.
        comparison.SplitCrossed(splits[1]);
        Assert.Equal(4, Field.AfterStage(goingIn, Fixtures.DriverId).WithStageStandings(standings).Line(comparison)!.Position);
    }

    [Fact]
    public void At_the_finish_the_position_uses_the_Drivers_stage_time()
    {
        // Going into SS2 the Driver is 5th. At split 1 the tower has Rival19 and Rival13 ahead, and the projected
        // 332,958 ms, a total of 829,236 ms, is behind Rival12 and Rival07 too. Rival13's 1:30 penalty in their
        // second split no longer drags the projection. The Driver ends SS2 4th overall.
        var (comparison, splits) = Stage(2, driverGoingInMs: 496_278);
        var goingIn = Read("ss1-board-overall.json");
        var standings = Read("ss2-board-overall.json");

        comparison.SplitCrossed(splits[0]);
        Assert.Equal(5, Field.AfterStage(goingIn, Fixtures.DriverId).WithStageStandings(standings).Line(comparison)!.Position);

        comparison.SplitCrossed(splits[1]);
        comparison.SplitCrossed(splits[2]);
        comparison.Finished(331_073);
        var line = Field.AfterStage(goingIn, Fixtures.DriverId).WithStageStandings(standings).Line(comparison)!;
        Assert.Equal(4, line.Position);
        Assert.Equal(5, line.GoingIn);
    }

    [Fact]
    public void Without_the_current_stage_standings_there_is_no_line_after_the_first_split()
    {
        var (comparison, splits) = Stage(3, driverGoingInMs: 827_351);
        comparison.SplitCrossed(splits[0]);

        Assert.Null(Field.AfterStage(Read("ss2-board-overall.json"), Fixtures.DriverId).Line(comparison));
    }

    [Fact]
    public void On_the_first_stage_there_is_no_line_until_the_first_split_and_no_going_in_position()
    {
        var (comparison, splits) = Stage(1, driverGoingInMs: 0);
        var standings = Read("ss1-board-overall.json");

        Assert.Null(Field.FirstStage().WithStageStandings(standings).Line(comparison));

        // Rivals Rival12, Rival07, Rival19, Rival13. The tower has Rival12 and Rival19 ahead, so 3rd, as the
        // rows show. Projected 491,461 ms, ahead of everyone else.
        comparison.SplitCrossed(splits[0]);
        comparison.SplitCrossed(splits[1]);
        var line = Field.FirstStage().WithStageStandings(standings).Line(comparison)!;
        Assert.Equal(3, line.Position);
        Assert.Null(line.GoingIn);
    }

    [Fact]
    public void Rivals_with_a_blank_stage_gap_are_left_out_of_the_projection()
    {
        // Only Rival07's splits are held: 531,329 x 64,545 / 66,266 = 517,530 ms, a total of 1,344,881 ms, ahead of
        // everyone else. The tower has Rival07 ahead by 2,261 ms overall.
        var (comparison, splits) = Stage(3, driverGoingInMs: 827_351, adjust: _ =>
        {
            var only = new HeldSplits();
            only.Add("player07", SplitsResponse.ParseSplitDurations(Fixtures.Read("ss3-splits-player07.json")));
            return only;
        });
        comparison.SplitCrossed(splits[0]);

        Assert.Equal(517_530, comparison.ProjectedStageTimeMs);
        Assert.Equal(2, Field.AfterStage(Read("ss2-board-overall.json"), Fixtures.DriverId).WithStageStandings(Read("ss3-board-overall.json")).Line(comparison)!.Position);
    }

    [Fact]
    public void Penalty_only_entries_do_not_count_for_the_position()
    {
        var (comparison, splits) = Stage(3, driverGoingInMs: 827_351);
        var standings = Read("ss3-board-overall.json");
        var withFiller = new Board(standings.Entries
            .Append(new BoardEntry("Filler", null, null, 0, 1_000, 1_000, 1_000, false))
            .ToList());
        comparison.SplitCrossed(splits[0]);
        comparison.SplitCrossed(splits[1]);

        Assert.Equal(4, Field.AfterStage(Read("ss2-board-overall.json"), Fixtures.DriverId).WithStageStandings(withFiller).Line(comparison)!.Position);
    }
    private static BoardEntry Finished(string id, long totalMs) => new(id, id, null, 0, totalMs, totalMs, 0, false);

    private static StageComparison FirstStage(params (string Id, long[] Splits)[] rivals)
    {
        var held = new HeldSplits();
        foreach (var r in rivals)
            held.Add(r.Id, r.Splits);
        return new StageComparison(rivals.Select(r => new Rival(r.Id, r.Id, r.Splits.Sum(), 0)).ToList(), held, splitsTotal: 3, driverGoingInMs: 0);
    }

    [Fact]
    public void The_projection_keeps_the_Drivers_pace_against_each_rival()
    {
        // Seen on stream: 0.7 s up on the fastest rival at split 1, yet "P2 in the rally". Rival time plus gap made
        // the Driver as slow as the slower rivals. 1% quicker than both rivals projects 297 s against either.
        var comparison = FirstStage(("fast", new long[] { 100_000, 100_000, 100_000 }), ("slow", new long[] { 110_000, 110_000, 110_000 }));
        comparison.SplitCrossed(99_000);

        Assert.Equal(297_000, comparison.ProjectedStageTimeMs);
        var standings = new Board(new[] { Finished("fast", 300_000), Finished("slow", 330_000) });
        Assert.Equal(1, Field.FirstStage().WithStageStandings(standings).Line(comparison)!.Position);
    }

    [Fact]
    public void The_line_never_puts_the_Driver_behind_a_rival_the_tower_shows_them_leading()
    {
        // A slow last sector, such as a penalty, drags the projection to 346.5 s, behind "fast" on 300 s.
        // The tower has the Driver ahead of both, so the line does too.
        var comparison = FirstStage(("fast", new long[] { 100_000, 100_000, 100_000 }), ("penalised", new long[] { 100_000, 100_000, 200_000 }));
        comparison.SplitCrossed(99_000);

        var standings = new Board(new[] { Finished("fast", 300_000), Finished("penalised", 400_000), Finished("other", 320_000) });
        Assert.Equal(2, Field.FirstStage().WithStageStandings(standings).Line(comparison)!.Position);
    }
}
