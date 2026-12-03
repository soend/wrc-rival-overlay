using WrcRivalOverlay.Core.RaceNet;

namespace WrcRivalOverlay.Core.Tests;

public sealed class SplitsCacheTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "splits-cache-" + Guid.NewGuid().ToString("N"), "nested");

    public void Dispose()
    {
        var parent = Path.GetDirectoryName(_folder)!;
        if (Directory.Exists(parent))
            Directory.Delete(parent, recursive: true);
    }

    [Fact]
    public void Saved_splits_are_read_back_after_a_restart()
    {
        new SplitsCache(_folder).Save("lb1", "p1", new long[] { 56_676, 61_002 });

        Assert.Equal(new long[] { 56_676, 61_002 }, new SplitsCache(_folder).TryGet("lb1", "p1"));
    }

    [Fact]
    public void Splits_are_keyed_by_leaderboard_and_driver()
    {
        var cache = new SplitsCache(_folder);
        cache.Save("lb1", "p1", new long[] { 1 });
        cache.Save("lb1", "p2", new long[] { 2 });
        cache.Save("lb2", "p1", new long[] { 3 });

        Assert.Equal(new long[] { 2 }, cache.TryGet("lb1", "p2"));
        Assert.Equal(new long[] { 3 }, cache.TryGet("lb2", "p1"));
        Assert.Null(cache.TryGet("lb2", "p2"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"splitMs\": [1, 2")]
    [InlineData("{ \"splitMs\": \"many\" }")]
    [InlineData("{ \"splitMs\": [1, \"two\"] }")]
    [InlineData("{ \"splitMs\": [] }")]
    [InlineData("[1, 2]")]
    public void Unreadable_cache_file_counts_as_not_held(string content)
    {
        var cache = new SplitsCache(_folder);
        cache.Save("lb1", "p1", new long[] { 1 });
        File.WriteAllText(Directory.GetFiles(_folder).Single(), content);

        Assert.Null(cache.TryGet("lb1", "p1"));
    }

    [Fact]
    public void Ids_that_are_not_plain_letters_and_digits_are_never_written()
    {
        var cache = new SplitsCache(_folder);
        cache.Save("../lb1", "p1", new long[] { 1 });
        cache.Save("lb1", "p/1", new long[] { 1 });

        Assert.Null(cache.TryGet("../lb1", "p1"));
        var parent = Path.GetDirectoryName(_folder)!;
        Assert.Empty(Directory.Exists(parent) ? Directory.GetFiles(parent, "*", SearchOption.AllDirectories) : Array.Empty<string>());
    }

    [Fact]
    public void Splits_of_a_closed_rally_are_deleted_and_open_ones_kept()
    {
        var cache = new SplitsCache(_folder);
        cache.Save("closedA", "p1", new long[] { 1 });
        cache.Save("closedB", "p2", new long[] { 2 });
        cache.Save("open1", "p1", new long[] { 3 });
        var rallies = new[]
        {
            new ClubRally("r1", "Rally Scandia", RallyStatus.Closed, 21,
                new[] { new RallyStage("closedA", 89, "Tovsli"), new RallyStage("closedB", 95, "Ljosdalstjønn"), new RallyStage(null, 88, "") }),
            new ClubRally("r2", "Rally Estonia", RallyStatus.Open, 21, new[] { new RallyStage("open1", 320, "Otepää") }),
        };

        cache.DeleteClosedRallies(rallies);

        Assert.Null(cache.TryGet("closedA", "p1"));
        Assert.Null(cache.TryGet("closedB", "p2"));
        Assert.Equal(new long[] { 3 }, cache.TryGet("open1", "p1"));
    }
}
