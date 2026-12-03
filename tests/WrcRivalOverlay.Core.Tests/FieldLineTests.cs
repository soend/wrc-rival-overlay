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

        // Average of rival stage time plus stage gap is 588,575.5 ms, so the projected total is 1,415,927 ms,
        // behind Rival12, Rival07, Rival19, Rival10 and Rival11.
        comparison.SplitCrossed(splits[0]);
        var line = Field.AfterStage(goingIn, Fixtures.DriverId).WithStageStandings(standings).Line(comparison)!;
        Assert.Equal(6, line.Position);
        Assert.Equal(4, line.GoingIn);

        // Projected total 1,391,801 ms. The Driver's own SS3 entry, 1,366,108 ms, does not count.
        comparison.SplitCrossed(splits[1]);
        Assert.Equal(4, Field.AfterStage(goingIn, Fixtures.DriverId).WithStageStandings(standings).Line(comparison)!.Position);
    }

    [Fact]
    public void At_the_finish_the_position_uses_the_Drivers_stage_time()
    {
        // Going into SS2 the Driver is 5th. A 1:30 penalty in Rival13's second split pulls the
        // projection down to 8th at split 1. The Driver ends SS2 4th overall.
        var (comparison, splits) = Stage(2, driverGoingInMs: 496_278);
        var goingIn = Read("ss1-board-overall.json");
        var standings = Read("ss2-board-overall.json");

        comparison.SplitCrossed(splits[0]);
        Assert.Equal(8, Field.AfterStage(goingIn, Fixtures.DriverId).WithStageStandings(standings).Line(comparison)!.Position);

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

        // Rivals Rival12, Rival07, Rival19, Rival13. Projected 490,898 ms, behind only Rival12.
        comparison.SplitCrossed(splits[0]);
        comparison.SplitCrossed(splits[1]);
        var line = Field.FirstStage().WithStageStandings(standings).Line(comparison)!;
        Assert.Equal(2, line.Position);
        Assert.Null(line.GoingIn);
    }

    [Fact]
    public void Rivals_with_a_blank_stage_gap_are_left_out_of_the_projection()
    {
        // Only Rival07's splits are held: 531,329 - 1,721 = 529,608 ms, a total of 1,356,959 ms,
        // behind Rival12 and Rival07.
        var (comparison, splits) = Stage(3, driverGoingInMs: 827_351, adjust: _ =>
        {
            var only = new HeldSplits();
            only.Add("player07", SplitsResponse.ParseSplitDurations(Fixtures.Read("ss3-splits-player07.json")));
            return only;
        });
        comparison.SplitCrossed(splits[0]);

        Assert.Equal(529_608, comparison.ProjectedStageTimeMs);
        Assert.Equal(3, Field.AfterStage(Read("ss2-board-overall.json"), Fixtures.DriverId).WithStageStandings(Read("ss3-board-overall.json")).Line(comparison)!.Position);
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
}
