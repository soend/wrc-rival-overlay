using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Telemetry;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>The Rally Japan recording against the RaceNet answers the plugin saved while it was driven.</summary>
public class RallyJapanRecordingTests
{
    private static readonly Lazy<List<StageFinished>> Finishes = new(() =>
    {
        var deriver = new StageEventDeriver();
        return RecordingReader.ReadFile(Path.Combine(Fixtures.JapanFolder, "recording", "samples.csv.gz"))
            .SelectMany(r => deriver.Push(r.Sample))
            .OfType<StageFinished>()
            .ToList();
    });

    // The rally's leaderboards in stage order, as the club answer lists them.
    private static readonly string[] Leaderboards = { "lb014", "lb015", "lb016", "lb017", "lb018", "lb013" };

    private static string Read(string fileName) => File.ReadAllText(Path.Combine(Fixtures.JapanFolder, "racenet", fileName));

    [Fact]
    public void The_shakedown_and_six_stages_finish_with_the_Drivers_board_times()
    {
        Assert.Equal(new long[] { 52_492, 229_691, 479_545, 432_676, 348_982, 475_527, 227_399 }, Finishes.Value.Select(f => f.StageTimeMs));
        for (var stage = 1; stage <= 6; stage++)
        {
            var board = Board.Parse(Read($"board-{Leaderboards[stage - 1]}-stage.json"));
            Assert.Equal(Finishes.Value[stage].StageTimeMs, board.Entries.Single(e => e.IsPlayerEntry).TimeMs);
        }
    }

    [Fact]
    public void Every_stages_split_times_from_the_game_add_up_to_its_result()
    {
        Assert.Empty(Finishes.Value[0].GameSplitsMs);
        Assert.Equal(new[] { 4, 8, 8, 8, 8, 4 }, Finishes.Value.Skip(1).Select(f => f.GameSplitsMs.Count));
        Assert.All(Finishes.Value.Skip(1), f => Assert.Equal(f.StageTimeMs, f.GameSplitsMs.Sum()));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void The_split_times_from_the_game_equal_the_Drivers_RaceNet_splits(int stage)
    {
        // SS1's own splits were never fetched: the next stage started the second RaceNet listed the result.
        var raceNet = SplitsResponse.ParseSplitDurations(Read($"splits-{Leaderboards[stage - 1]}-{Fixtures.DriverId}.json"));

        Assert.Equal(raceNet, Finishes.Value[stage].GameSplitsMs);
    }
}
