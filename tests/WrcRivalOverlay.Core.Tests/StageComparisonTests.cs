using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Rivals;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>
/// SS3 seen from the Driver's seat, 4th going in at 13:47.351, against Rival07, Rival19, Rival16 and Rival04.
/// The Driver's split durations come from the Driver's own SS3 splits response, which the fixtures README says equal
/// the recording's stage_previous_split_time values. Expected gaps were worked out from the fixture files.
/// </summary>
public class StageComparisonTests
{
    private const long DriverGoingInMs = 827_351;
    private const long DriverStageTimeMs = 538_757;
    private static readonly long[] DriverSplits = { 64_545, 64_187, 64_358, 63_642, 63_708, 68_346, 78_669, 71_302 };

    private const string Rival07 = "player07";
    private const string Rival04 = "player04";
    private const string Rival16 = "player16";

    private static IReadOnlyList<Rival> Ss3Rivals() =>
        RivalSelection.PickAfterPreviousStage(
            Board.Parse(Fixtures.Read("ss2-board-overall.json")), Board.Parse(Fixtures.Read("ss3-board-stage.json")),
            Fixtures.DriverId, new HeldSplits(), rivalsPerSide: 2);

    private static IReadOnlyList<long>? Ss3Splits(string wrcPlayerId) =>
        SplitsResponse.ParseSplitDurations(Fixtures.Read($"ss3-splits-{wrcPlayerId}.json"));

    private static HeldSplits Ss3HeldSplits(params string[] except)
    {
        var held = new HeldSplits();
        foreach (var rival in Ss3Rivals().Where(r => !except.Contains(r.WrcPlayerId)))
            held.Add(rival.WrcPlayerId, Ss3Splits(rival.WrcPlayerId));
        return held;
    }

    private static StageComparison Ss3Comparison(HeldSplits? held = null) =>
        new(Ss3Rivals(), held ?? Ss3HeldSplits(), splitsTotal: 8, driverGoingInMs: DriverGoingInMs);

    private static long?[] StageGaps(StageComparison c) => c.Gaps.Select(g => g.StageGapMs).ToArray();

    private static long[] OverallGaps(StageComparison c) => c.Gaps.Select(g => g.OverallGapMs).ToArray();

    [Fact]
    public void Before_the_first_split_the_stage_gap_is_blank_and_the_overall_gap_is_the_going_in_difference()
    {
        var comparison = Ss3Comparison();

        Assert.Equal(new[] { "Rival07", "Rival19", "Rival16", "Rival04" }, comparison.Gaps.Select(g => g.Rival.DisplayName));
        Assert.Equal(new long?[] { null, null, null, null }, StageGaps(comparison));
        Assert.Equal(new long[] { 3_982, 1_909, -18_001, -24_836 }, OverallGaps(comparison));
        Assert.Equal(0, comparison.SplitsDone);
        Assert.Null(comparison.DriverTimeMs);
    }

    [Fact]
    public void At_each_split_the_stage_gap_is_the_difference_of_cumulative_times()
    {
        var comparison = Ss3Comparison();

        comparison.SplitCrossed(DriverSplits[0]);
        Assert.Equal(new long?[] { -1_721, -433, -681, -2_110 }, StageGaps(comparison));
        Assert.Equal(new long[] { 2_261, 1_476, -18_682, -26_946 }, OverallGaps(comparison));

        comparison.SplitCrossed(DriverSplits[1]);
        comparison.SplitCrossed(DriverSplits[2]);
        Assert.Equal(3, comparison.SplitsDone);
        Assert.Equal(193_090, comparison.DriverTimeMs);
        Assert.Equal(new long?[] { -231, 902, -787, -100_628 }, StageGaps(comparison));
        Assert.Equal(new long[] { 3_751, 2_811, -18_788, -125_464 }, OverallGaps(comparison));
    }

    [Fact]
    public void At_the_finish_the_gaps_use_the_stage_result_time()
    {
        var comparison = Ss3Comparison();
        foreach (var split in DriverSplits.Take(7))
            comparison.SplitCrossed(split);

        comparison.Finished(DriverStageTimeMs);

        Assert.True(comparison.IsFinished);
        Assert.Equal(8, comparison.SplitsDone);
        Assert.Equal(DriverStageTimeMs, comparison.DriverTimeMs);
        Assert.Equal(new long?[] { 7_428, 5_887, -108_518, -109_016 }, StageGaps(comparison));
        Assert.Equal(new long[] { 11_410, 7_796, -126_519, -133_852 }, OverallGaps(comparison));
    }

    [Fact]
    public void A_differing_RaceNet_result_after_the_finish_recalculates_the_gaps()
    {
        var comparison = Ss3Comparison();
        foreach (var split in DriverSplits.Take(7))
            comparison.SplitCrossed(split);
        comparison.Finished(DriverStageTimeMs);

        comparison.Finished(DriverStageTimeMs + 5_000); // say RaceNet added a 5 second penalty

        Assert.Equal(DriverStageTimeMs + 5_000, comparison.DriverTimeMs);
        Assert.Equal(new long?[] { 12_428, 10_887, -103_518, -104_016 }, StageGaps(comparison));
        Assert.Equal(new long[] { 16_410, 12_796, -121_519, -128_852 }, OverallGaps(comparison));
    }

    [Fact]
    public void Rival_with_a_different_split_count_has_a_blank_stage_gap_until_the_finish()
    {
        var held = Ss3HeldSplits();
        held.Add(Rival16, Ss3Splits(Rival16)!.Take(7).ToList()); // 7 splits on an 8-split stage
        var comparison = Ss3Comparison(held);

        comparison.SplitCrossed(DriverSplits[0]);
        var rival16 = comparison.Gaps[2];
        Assert.Null(rival16.StageGapMs);
        Assert.Equal(-18_001, rival16.OverallGapMs);
        Assert.Equal(-1_721, comparison.Gaps[0].StageGapMs);

        foreach (var split in DriverSplits.Skip(1).Take(6))
            comparison.SplitCrossed(split);
        Assert.Null(comparison.Gaps[2].StageGapMs);

        comparison.Finished(DriverStageTimeMs);
        Assert.Equal(-108_518, comparison.Gaps[2].StageGapMs);
        Assert.Equal(-126_519, comparison.Gaps[2].OverallGapMs);
    }

    [Fact]
    public void Late_arriving_rival_joins_at_the_next_split()
    {
        var comparison = Ss3Comparison(Ss3HeldSplits(except: Rival04));

        comparison.SplitCrossed(DriverSplits[0]);
        Assert.Null(comparison.Gaps[3].StageGapMs);
        Assert.Equal(-24_836, comparison.Gaps[3].OverallGapMs);

        comparison.RivalSplitsArrived(Rival04, Ss3Splits(Rival04));
        Assert.Null(comparison.Gaps[3].StageGapMs);

        comparison.SplitCrossed(DriverSplits[1]);
        Assert.Equal(-99_848, comparison.Gaps[3].StageGapMs);
        Assert.Equal(-124_684, comparison.Gaps[3].OverallGapMs);
    }

    [Fact]
    public void First_rival_splits_to_arrive_show_at_once_filled_for_the_splits_passed()
    {
        var comparison = Ss3Comparison(new HeldSplits());
        comparison.SplitCrossed(DriverSplits[0]);
        comparison.SplitCrossed(DriverSplits[1]);
        Assert.False(comparison.HasRivalSplits);

        comparison.RivalSplitsArrived(Rival07, Ss3Splits(Rival07));
        Assert.True(comparison.HasRivalSplits);
        Assert.Equal(new long?[] { -676, null, null, null }, StageGaps(comparison));

        comparison.RivalSplitsArrived("player19", Ss3Splits("player19")); // Rival19
        Assert.Equal(new long?[] { -676, null, null, null }, StageGaps(comparison));

        comparison.SplitCrossed(DriverSplits[2]);
        Assert.Equal(new long?[] { -231, 902, null, null }, StageGaps(comparison));
    }

    [Fact]
    public void Rival_splits_arriving_before_the_first_split_are_used_at_once()
    {
        // Seen on stream: SS1 showed one rival until split 1, though all four were picked at the start.
        var comparison = Ss3Comparison(new HeldSplits());

        comparison.RivalSplitsArrived(Rival07, Ss3Splits(Rival07));
        comparison.RivalSplitsArrived(Rival04, Ss3Splits(Rival04));

        Assert.True(comparison.UsesSplitsOf(Rival07));
        Assert.True(comparison.UsesSplitsOf(Rival04));
    }

    [Fact]
    public void Splits_added_to_the_held_splits_after_the_comparison_starts_do_not_change_gaps_on_their_own()
    {
        var held = Ss3HeldSplits(except: Rival04);
        var comparison = Ss3Comparison(held);
        comparison.SplitCrossed(DriverSplits[0]);

        held.Add(Rival04, Ss3Splits(Rival04));

        Assert.Null(comparison.Gaps[3].StageGapMs);
    }

    [Fact]
    public void On_the_first_stage_the_overall_gap_equals_the_stage_gap()
    {
        var ss1 = Board.Parse(Fixtures.Read("ss1-board-stage.json"));
        var held = new HeldSplits();
        foreach (var entry in ss1.Entries)
            held.Add(entry.WrcPlayerId!, SplitsResponse.ParseSplitDurations(Fixtures.Read($"ss1-splits-{entry.WrcPlayerId}.json")));
        var rivals = RivalSelection.PickOnFirstStage(ss1, Fixtures.DriverId, held, rivalsPerSide: 2);
        var comparison = new StageComparison(rivals, held, splitsTotal: 8, driverGoingInMs: 0);

        Assert.Equal(new long[] { 0, 0, 0, 0 }, OverallGaps(comparison));

        comparison.SplitCrossed(86_459);
        comparison.SplitCrossed(70_839);

        // Rival12, Rival07, Rival19, Rival13
        Assert.Equal(new long?[] { 2_484, -1_301, 1_512, -3_037 }, StageGaps(comparison));
        Assert.Equal(new long[] { 2_484, -1_301, 1_512, -3_037 }, OverallGaps(comparison));
    }

    [Fact]
    public void Rival_whose_splits_turn_out_missing_after_the_pick_keeps_a_blank_stage_gap_until_the_finish()
    {
        var comparison = Ss3Comparison(Ss3HeldSplits(except: Rival04));
        comparison.RivalSplitsArrived(Rival04, null);

        foreach (var split in DriverSplits.Take(7))
            comparison.SplitCrossed(split);
        Assert.Null(comparison.Gaps[3].StageGapMs);
        Assert.Equal(-24_836, comparison.Gaps[3].OverallGapMs);

        comparison.Finished(DriverStageTimeMs);
        Assert.Equal(-109_016, comparison.Gaps[3].StageGapMs);
    }

    [Fact]
    public void Tells_which_rivals_have_splits_in_use()
    {
        var comparison = Ss3Comparison(Ss3HeldSplits(except: Rival04));
        comparison.SplitCrossed(DriverSplits[0]);
        comparison.RivalSplitsArrived(Rival04, Ss3Splits(Rival04));

        Assert.True(comparison.UsesSplitsOf(Rival07));
        Assert.False(comparison.UsesSplitsOf(Rival04));

        comparison.SplitCrossed(DriverSplits[1]);
        Assert.True(comparison.UsesSplitsOf(Rival04));
    }

    [Fact]
    public void Splits_waiting_for_the_next_split_are_used_at_the_finish()
    {
        var comparison = Ss3Comparison(Ss3HeldSplits(except: Rival04));
        foreach (var split in DriverSplits.Take(7))
            comparison.SplitCrossed(split);
        comparison.RivalSplitsArrived(Rival04, Ss3Splits(Rival04));

        comparison.Finished(DriverStageTimeMs);

        Assert.True(comparison.UsesSplitsOf(Rival04));
    }
}
