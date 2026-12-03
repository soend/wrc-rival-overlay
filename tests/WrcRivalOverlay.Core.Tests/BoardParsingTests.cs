using WrcRivalOverlay.Core.RaceNet;

namespace WrcRivalOverlay.Core.Tests;

public class BoardParsingTests
{
    [Fact]
    public void Overall_board_lists_every_entry_in_order_with_times_in_milliseconds()
    {
        var board = Board.Parse(Fixtures.Read("ss2-board-overall.json"));

        Assert.Equal(18, board.Entries.Count);
        Assert.True(board.IsPlayerInLeaderboard);
        Assert.Null(board.Next);

        var leader = board.Entries[0];
        Assert.Equal("Rival12", leader.DisplayName);
        Assert.Equal("player12", leader.WrcPlayerId);
        Assert.Equal(1, leader.Rank);
        Assert.Equal(330_746, leader.TimeMs);
        Assert.Equal(818_496, leader.TimeAccumulatedMs);
        Assert.False(leader.IsPlayerEntry);

        var driver = board.Entries[3];
        Assert.Equal("Driver", driver.DisplayName);
        Assert.True(driver.IsPlayerEntry);
        Assert.Equal(827_351, driver.TimeAccumulatedMs);
    }

    [Fact]
    public void Entry_with_null_ids_parses_with_its_penalty_as_its_time()
    {
        var board = Board.Parse(Fixtures.Read("ss5-board-stage.json"));

        var filler = board.Entries.Single(e => e.DisplayName == "Rival18");
        Assert.Null(filler.WrcPlayerId);
        Assert.Null(filler.LeaderboardId);
        Assert.Equal(1_500_000, filler.TimeMs);
        Assert.Equal(1_500_000, filler.TimePenaltyMs);
        Assert.Equal(3_913_423, filler.TimeAccumulatedMs);
    }

    [Fact]
    public void Entry_without_a_readable_time_is_left_out()
    {
        const string json = """
            { "entries": [
                { "displayName": "A", "wrcPlayerId": "a", "rank": 1, "time": "00:05:00.0000000", "timeAccumulated": "00:05:00.0000000", "playerEntry": false },
                { "displayName": "B", "wrcPlayerId": "b", "rank": 2, "time": "DNF", "timeAccumulated": "00:06:00.0000000", "playerEntry": false }
              ], "isPlayerInLeaderboard": false, "next": null }
            """;

        var board = Board.Parse(json);

        Assert.Equal(new[] { "A" }, board.Entries.Select(e => e.DisplayName));
    }
}

public class SplitsParsingTests
{
    [Fact]
    public void Splits_response_gives_the_duration_of_each_split()
    {
        var splits = SplitsResponse.ParseSplitDurations(Fixtures.Read("ss1-splits-player02.json"));

        Assert.Equal(new long[] { 92_521, 75_205, 55_320, 50_232, 55_280, 64_793, 56_675, 90_760 }, splits);
        Assert.Equal(540_786, splits!.Sum()); // Rival02's SS1 board time, 00:09:00.786
    }

    [Theory]
    [InlineData("""{ "data": { "player": { "performanceAnalysisMetadata": { "sectorTimes": null } } } }""")]
    [InlineData("""{ "data": { "player": { "performanceAnalysisMetadata": { "sectorTimes": [] } } } }""")]
    [InlineData("""{ "data": { "player": null, "rival": null } }""")]
    [InlineData("""{ "data": { "player": { "performanceAnalysisMetadata": { "sectorTimes": ["00:56:676", "later"] } } } }""")]
    public void Splits_response_without_readable_split_times_gives_null(string json)
    {
        Assert.Null(SplitsResponse.ParseSplitDurations(json));
    }
}

public class FixtureFactsTests
{
    [Fact]
    public void Every_drivers_split_durations_sum_to_their_board_time()
    {
        var checkedCount = 0;
        for (var stage = 1; stage <= 6; stage++)
        {
            foreach (var entry in Board.Parse(Fixtures.Read($"ss{stage}-board-stage.json")).Entries.Where(e => e.WrcPlayerId != null))
            {
                var splits = SplitsResponse.ParseSplitDurations(Fixtures.Read($"ss{stage}-splits-{entry.WrcPlayerId}.json"));
                Assert.Equal(entry.TimeMs, splits!.Sum());
                checkedCount++;
            }
        }
        Assert.Equal(98, checkedCount);
    }
}
