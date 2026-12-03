using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Rivals;

namespace WrcRivalOverlay.Core.Tests;

public class RivalSelectionTests
{
    private static Board StageResults(int stage) => Board.Parse(Fixtures.Read($"ss{stage}-board-stage.json"));

    private static Board OverallAfter(int stage) => Board.Parse(Fixtures.Read($"ss{stage}-board-overall.json"));

    /// <summary>Every splits response saved for the stage, as the client would hold them after fetching.</summary>
    private static HeldSplits AllSplits(int stage)
    {
        var held = new HeldSplits();
        foreach (var entry in StageResults(stage).Entries.Where(e => e.WrcPlayerId != null))
            held.Add(entry.WrcPlayerId!, SplitsResponse.ParseSplitDurations(Fixtures.Read($"ss{stage}-splits-{entry.WrcPlayerId}.json")));
        return held;
    }

    private static string[] Names(IEnumerable<Rival> rivals) => rivals.Select(r => r.DisplayName).ToArray();

    [Fact]
    public void First_stage_takes_the_fastest_eligible_drivers_on_the_stage()
    {
        var rivals = RivalSelection.PickOnFirstStage(StageResults(1), Fixtures.DriverId, AllSplits(1), rivalsPerSide: 2);

        Assert.Equal(new[] { "Rival12", "Rival07", "Rival19", "Rival13" }, Names(rivals));
        Assert.Equal(487_750, rivals[0].StageTimeMs);
        Assert.Equal(0, rivals[0].GoingInTimeMs);
    }

    [Fact]
    public void First_stage_skips_a_driver_whose_result_has_no_splits()
    {
        var splits = AllSplits(1);
        splits.Add("player07", null); // Rival07

        var rivals = RivalSelection.PickOnFirstStage(StageResults(1), Fixtures.DriverId, splits, rivalsPerSide: 2);

        Assert.Equal(new[] { "Rival12", "Rival19", "Rival13", "Rival04" }, Names(rivals));
    }

    [Fact]
    public void Later_stage_takes_the_nearest_eligible_drivers_ahead_and_behind_in_the_standings_going_in()
    {
        // Going into SS3 the Driver is 4th: Rival07 2nd, Rival19 3rd, Rival16 5th, Rival04 6th.
        var rivals = RivalSelection.PickAfterPreviousStage(OverallAfter(2), StageResults(3), Fixtures.DriverId, AllSplits(3), rivalsPerSide: 2);

        Assert.Equal(new[] { "Rival07", "Rival19", "Rival16", "Rival04" }, Names(rivals));
        Assert.Equal(531_329, rivals[0].StageTimeMs);
        Assert.Equal(823_369, rivals[0].GoingInTimeMs);
    }

    [Fact]
    public void Leader_takes_all_rivals_from_behind()
    {
        // Seen from Rival12's seat, who leads going into SS3. Driver is an ordinary driver here.
        var rivals = RivalSelection.PickAfterPreviousStage(OverallAfter(2), StageResults(3), "player12", AllSplits(3), rivalsPerSide: 2);

        Assert.Equal(new[] { "Rival07", "Rival19", "Driver", "Rival16" }, Names(rivals));
    }

    [Fact]
    public void Last_placed_driver_takes_all_rivals_from_ahead()
    {
        // Seen from Rival02's seat, last of 16 going into SS2.
        var rivals = RivalSelection.PickAfterPreviousStage(OverallAfter(1), StageResults(2), "player02", AllSplits(2), rivalsPerSide: 2);

        Assert.Equal(new[] { "Rival10", "Rival15", "Rival09", "Rival06" }, Names(rivals));
    }

    [Fact]
    public void Later_stage_skips_a_driver_absent_from_the_stage_board()
    {
        // Seen from Rival17's seat, 16th of 17 going into SS5. Rival06, 14th, has no SS5 result.
        // Rival18, 17th, is on the SS5 board only as a penalty entry with a null id, so the side behind is empty.
        var rivals = RivalSelection.PickAfterPreviousStage(OverallAfter(4), StageResults(5), "player17", AllSplits(5), rivalsPerSide: 2);

        Assert.Equal(new[] { "Rival13", "Rival16", "Rival04", "Rival02" }, Names(rivals));
    }

    [Fact]
    public void Later_stage_skips_a_driver_whose_result_has_no_splits_and_walks_further_out()
    {
        var splits = AllSplits(3);
        splits.Add("player19", null); // Rival19, 3rd, right ahead of the Driver

        var rivals = RivalSelection.PickAfterPreviousStage(OverallAfter(2), StageResults(3), Fixtures.DriverId, splits, rivalsPerSide: 2);

        Assert.Equal(new[] { "Rival12", "Rival07", "Rival16", "Rival04" }, Names(rivals));
    }

    [Fact]
    public void A_driver_whose_splits_are_not_fetched_yet_is_still_eligible()
    {
        var rivals = RivalSelection.PickAfterPreviousStage(OverallAfter(2), StageResults(3), Fixtures.DriverId, new HeldSplits(), rivalsPerSide: 2);

        Assert.Equal(new[] { "Rival07", "Rival19", "Rival16", "Rival04" }, Names(rivals));
    }

    [Fact]
    public void With_fewer_eligible_drivers_than_wanted_all_of_them_are_rivals()
    {
        var splits = new HeldSplits();
        foreach (var entry in StageResults(3).Entries.Where(e => e.DisplayName is not ("Rival12" or "Rival02")))
            splits.Add(entry.WrcPlayerId!, null);

        var rivals = RivalSelection.PickAfterPreviousStage(OverallAfter(2), StageResults(3), Fixtures.DriverId, splits, rivalsPerSide: 2);

        Assert.Equal(new[] { "Rival12", "Rival02" }, Names(rivals));
    }

    [Fact]
    public void With_no_eligible_driver_there_are_no_rivals()
    {
        var onlyTheDriver = new Board(StageResults(3).Entries.Where(e => e.IsPlayerEntry).ToList());

        Assert.Empty(RivalSelection.PickAfterPreviousStage(OverallAfter(2), onlyTheDriver, Fixtures.DriverId, AllSplits(3), rivalsPerSide: 2));
        Assert.Empty(RivalSelection.PickOnFirstStage(onlyTheDriver, Fixtures.DriverId, AllSplits(3), rivalsPerSide: 2));
    }

    [Fact]
    public void Driver_missing_from_the_standings_going_in_is_placed_below_everyone()
    {
        // Rival17 has no SS1 result, so is not in the standings going into SS2.
        var rivals = RivalSelection.PickAfterPreviousStage(OverallAfter(1), StageResults(2), "player17", AllSplits(2), rivalsPerSide: 2);

        Assert.Equal(new[] { "Rival15", "Rival09", "Rival06", "Rival02" }, Names(rivals));
    }
}
