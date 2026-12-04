using System.Globalization;
using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Rivals;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>
/// SS3 from the Driver's seat, as in <see cref="StageComparisonTests"/>. Going in from SS2: Rival12 P1, Rival07 P2,
/// Rival19 P3, the Driver P4 at 13:47.351, Rival16 P5, Rival04 P6, Rival11 P7. First-split times on SS3:
/// Rival07 66.266, Rival19 64.978, Rival16 65.226, Rival04 66.655, from their splits responses.
/// </summary>
public class FieldRowsTests
{
    private const string Rival16 = "player16";
    private const string Rival04 = "player04";
    private static readonly Board GoingIn = Board.Parse(Fixtures.Read("ss2-board-overall.json"));

    private static (StageComparison, HeldSplits) Ss3(params string[] withoutSplits)
    {
        var held = new HeldSplits();
        foreach (var id in withoutSplits)
            held.Add(id, null);
        var stage = Board.Parse(Fixtures.Read("ss3-board-stage.json"));
        var rivals = RivalSelection.PickAfterPreviousStage(GoingIn, stage, Fixtures.DriverId, held, rivalsPerSide: 2);
        foreach (var rival in rivals)
            held.Add(rival.WrcPlayerId, SplitsResponse.ParseSplitDurations(Fixtures.Read($"ss3-splits-{rival.WrcPlayerId}.json")));
        return (new StageComparison(rivals, held, splitsTotal: 8, driverGoingInMs: 827_351), held);
    }

    private static string[] Describe(IReadOnlyList<OverlayRow> rows) =>
        rows.Select(r => r.IsDriver
            ? $"P{r.Position} {r.Name} {r.StageTimeMs?.ToString(CultureInfo.InvariantCulture) ?? "-"}"
            : $"P{r.Position} {r.Name} {r.StageGapMs?.ToString(CultureInfo.InvariantCulture) ?? "-"} {r.OverallGapMs}").ToArray();

    [Fact]
    public void Before_the_first_split_the_rows_keep_the_going_in_order()
    {
        var (comparison, _) = Ss3();

        var rows = Field.AfterStage(GoingIn, Fixtures.DriverId).Rows(comparison, "Driver");

        Assert.Equal(new[]
        {
            "P2 Rival07 - 3982", "P3 Rival19 - 1909", "P4 Driver -", "P5 Rival16 - -18001", "P6 Rival04 - -24836",
        }, Describe(rows));
    }

    [Fact]
    public void A_rival_moves_below_the_Driver_when_the_overall_gap_changes_sign()
    {
        var (comparison, _) = Ss3();

        // 50 seconds to the first split puts the Driver 12.284 ahead of Rival07 and 13.069 ahead of Rival19 overall.
        comparison.SplitCrossed(50_000);
        var rows = Field.AfterStage(GoingIn, Fixtures.DriverId).Rows(comparison, "Driver");

        Assert.Equal(new[]
        {
            "P2 Driver 50000", "P3 Rival07 -16266 -12284", "P4 Rival19 -14978 -13069",
            "P5 Rival16 -15226 -33227", "P6 Rival04 -16655 -41491",
        }, Describe(rows));
    }

    [Fact]
    public void A_rival_level_on_overall_time_keeps_the_going_in_order()
    {
        var (comparison, _) = Ss3();

        // Level with Rival07 overall. The gap has fallen to zero but not changed sign, so Rival07 stays above.
        comparison.SplitCrossed(62_284);
        var rows = Describe(Field.AfterStage(GoingIn, Fixtures.DriverId).Rows(comparison, "Driver"));

        Assert.Equal("P2 Rival07 -3982 0", rows[0]);
        Assert.Equal("P3 Driver 62284", rows[1]);
    }

    [Fact]
    public void On_a_first_stage_before_the_first_split_the_Driver_starts_below_the_rivals()
    {
        var ss1 = Board.Parse(Fixtures.Read("ss1-board-stage.json"));
        var held = new HeldSplits();
        var rivals = RivalSelection.PickOnFirstStage(ss1, Fixtures.DriverId, held, rivalsPerSide: 1);
        foreach (var rival in rivals)
            held.Add(rival.WrcPlayerId, SplitsResponse.ParseSplitDurations(Fixtures.Read($"ss1-splits-{rival.WrcPlayerId}.json")));

        var rows = Describe(Field.FirstStage().Rows(new StageComparison(rivals, held, 8, 0), "Driver"));

        Assert.Equal(new[] { "P1 Rival12 - 0", "P2 Rival07 - 0", "P3 Driver -" }, rows);
    }

    [Fact]
    public void Positions_are_the_going_in_places_of_the_drivers_shown()
    {
        // Rival16 has no splits, so the pick walks on to Rival11 in 7th and 5th is not on the tower.
        var (comparison, _) = Ss3(withoutSplits: Rival16);

        var rows = Field.AfterStage(GoingIn, Fixtures.DriverId).Rows(comparison, "Driver");

        Assert.Equal(new[] { 2, 3, 4, 6, 7 }, rows.Select(r => r.Position));
        Assert.Equal(new[] { "Rival07", "Rival19", "Driver", "Rival04", "Rival11" }, rows.Select(r => r.Name));
    }

    [Fact]
    public void A_rival_whose_splits_are_not_in_use_has_no_row()
    {
        var (_, held) = Ss3();
        var rivals = RivalSelection.PickAfterPreviousStage(GoingIn, Board.Parse(Fixtures.Read("ss3-board-stage.json")),
            Fixtures.DriverId, new HeldSplits(), rivalsPerSide: 2);
        var partial = new HeldSplits();
        foreach (var rival in rivals.Where(r => r.WrcPlayerId != Rival04))
            partial.Add(rival.WrcPlayerId, held.Get(rival.WrcPlayerId));
        var comparison = new StageComparison(rivals, partial, splitsTotal: 8, driverGoingInMs: 827_351);

        var rows = Field.AfterStage(GoingIn, Fixtures.DriverId).Rows(comparison, "Driver");

        Assert.DoesNotContain("Rival04", rows.Select(r => r.Name));
        Assert.Equal(new[] { 2, 3, 4, 5 }, rows.Select(r => r.Position));
    }

    [Fact]
    public void On_a_first_stage_the_rows_are_numbered_from_the_top()
    {
        var ss1 = Board.Parse(Fixtures.Read("ss1-board-stage.json"));
        var held = new HeldSplits();
        var rivals = RivalSelection.PickOnFirstStage(ss1, Fixtures.DriverId, held, rivalsPerSide: 2);
        foreach (var rival in rivals)
            held.Add(rival.WrcPlayerId, SplitsResponse.ParseSplitDurations(Fixtures.Read($"ss1-splits-{rival.WrcPlayerId}.json")));
        var comparison = new StageComparison(rivals, held, splitsTotal: 8, driverGoingInMs: 0);

        // SS1 splits 1 and 2 from the recording: Rival12 +2.484, Rival07 -1.301, Rival19 +1.512, Rival13 -3.037.
        comparison.SplitCrossed(86_459);
        comparison.SplitCrossed(70_839);
        var rows = Field.FirstStage().Rows(comparison, "Driver");

        Assert.Equal(new[]
        {
            "P1 Rival12 2484 2484", "P2 Rival19 1512 1512", "P3 Driver 157298", "P4 Rival07 -1301 -1301", "P5 Rival13 -3037 -3037",
        }, Describe(rows));
    }

    [Fact]
    public void In_stage_order_the_rows_follow_the_stage_gap_and_keep_their_own_rally_places()
    {
        var (comparison, _) = Ss3();

        // 65 seconds to the first split: Rival19 0.022 behind on the stage, the others ahead. Overall, Rival07 and
        // Rival19 are still ahead of the Driver.
        comparison.SplitCrossed(65_000);
        var rows = Field.AfterStage(GoingIn, Fixtures.DriverId).Rows(comparison, "Driver", TowerOrder.StageTime);

        Assert.Equal(new[]
        {
            "P3 Rival19 22 1931", "P4 Driver 65000", "P5 Rival16 -226 -18227", "P2 Rival07 -1266 2716", "P6 Rival04 -1655 -26491",
        }, Describe(rows));
    }

    [Fact]
    public void In_stage_order_before_the_first_split_the_rows_keep_the_going_in_order()
    {
        var (comparison, _) = Ss3();

        var rows = Field.AfterStage(GoingIn, Fixtures.DriverId).Rows(comparison, "Driver", TowerOrder.StageTime);

        Assert.Equal(new[]
        {
            "P2 Rival07 - 3982", "P3 Rival19 - 1909", "P4 Driver -", "P5 Rival16 - -18001", "P6 Rival04 - -24836",
        }, Describe(rows));
    }

    [Fact]
    public void In_stage_order_a_rival_level_on_the_stage_keeps_the_going_in_order()
    {
        var (comparison, _) = Ss3();

        // Level with Rival16 at the first split, 65.226. Rival16 was behind going in, so stays below.
        comparison.SplitCrossed(65_226);
        var rows = Describe(Field.AfterStage(GoingIn, Fixtures.DriverId).Rows(comparison, "Driver", TowerOrder.StageTime));

        Assert.Equal("P4 Driver 65226", rows[1]);
        Assert.Equal("P5 Rival16 0 -18001", rows[2]);
    }

    [Fact]
    public void On_a_first_stage_stage_order_is_the_rally_order()
    {
        var ss1 = Board.Parse(Fixtures.Read("ss1-board-stage.json"));
        var held = new HeldSplits();
        var rivals = RivalSelection.PickOnFirstStage(ss1, Fixtures.DriverId, held, rivalsPerSide: 2);
        foreach (var rival in rivals)
            held.Add(rival.WrcPlayerId, SplitsResponse.ParseSplitDurations(Fixtures.Read($"ss1-splits-{rival.WrcPlayerId}.json")));
        var comparison = new StageComparison(rivals, held, splitsTotal: 8, driverGoingInMs: 0);
        comparison.SplitCrossed(86_459);

        Assert.Equal(Describe(Field.FirstStage().Rows(comparison, "Driver")),
            Describe(Field.FirstStage().Rows(comparison, "Driver", TowerOrder.StageTime)));
    }

    [Fact]
    public void A_Driver_level_with_a_rival_going_in_takes_the_higher_place_on_the_rows_and_the_line()
    {
        // RaceNet lists Rival19 3rd and the Driver 4th, both at 13:47.351.
        var level = new Board(GoingIn.Entries.Select(e => e.WrcPlayerId == "player19"
            ? new BoardEntry(e.DisplayName, e.WrcPlayerId, e.LeaderboardId, e.Rank, e.TimeMs, 827_351, e.TimePenaltyMs, e.IsPlayerEntry)
            : e).ToList());
        var field = Field.AfterStage(level, Fixtures.DriverId);
        var (_, held) = Ss3();
        var rivals = RivalSelection.PickAfterPreviousStage(field, Board.Parse(Fixtures.Read("ss3-board-stage.json")), held, rivalsPerSide: 2);
        var comparison = new StageComparison(rivals, held, splitsTotal: 8, driverGoingInMs: field.DriverGoingInMs);

        var rows = field.Rows(comparison, "Driver");

        Assert.Equal(3, field.DriverGoingIn);
        Assert.Equal(3, field.Line(comparison)!.GoingIn);
        Assert.Equal("P3 Driver -", Describe(rows)[1]);
        Assert.Equal(4, rows.Single(r => r.Name == "Rival19").Position);
    }
}
