using WrcRivalOverlay.Replay;

namespace WrcRivalOverlay.Core.Tests;

public class ReplayCommandTests
{
    [Fact]
    public void Two_paths_alone_play_everything_at_recorded_speed_on_the_default_port()
    {
        var options = ReplayCommand.Parse(new[] { "rec.csv.gz", "racenet" });

        Assert.Equal(new ReplayOptions("rec.csv.gz", "racenet"), options);
        Assert.Equal(8889, options.Port);
        Assert.Equal(1, options.Speed);
        Assert.Null(options.FromStage);
        Assert.Null(options.Account);
    }

    [Fact]
    public void Options_can_come_in_any_order()
    {
        var options = ReplayCommand.Parse(new[] { "--speed", "2.5", "rec.csv", "--from-stage", "3", "racenet", "--port", "9000", "--account", "Driver" });

        Assert.Equal(new ReplayOptions("rec.csv", "racenet") { Port = 9000, Speed = 2.5, FromStage = 3, Account = "Driver" }, options);
    }

    [Theory]
    [InlineData("rec.csv")]
    [InlineData("rec.csv", "racenet", "extra")]
    [InlineData("rec.csv", "racenet", "--speed")]
    [InlineData("rec.csv", "racenet", "--speed", "0")]
    [InlineData("rec.csv", "racenet", "--speed", "fast")]
    [InlineData("rec.csv", "racenet", "--port", "80")]
    [InlineData("rec.csv", "racenet", "--port", "70000")]
    [InlineData("rec.csv", "racenet", "--from-stage", "0")]
    [InlineData("rec.csv", "racenet", "--colour", "red")]
    public void Bad_arguments_are_refused(params string[] args)
    {
        Assert.Throws<ArgumentException>(() => ReplayCommand.Parse(args));
    }

    [Theory]
    [InlineData(1, 152.383)]
    [InlineData(3, 1238.665)]
    [InlineData(6, 3105.048)]
    public void A_stage_starts_at_its_first_sample_after_the_shakedown(int stage, double seconds)
    {
        var first = RecordingStages.From(Recording.Scandia, stage).First();

        Assert.Equal(seconds, first.RecordingSeconds, tolerance: 0.001);
        Assert.False(first.Sample.Shakedown);
        Assert.Equal(LiveScandia.Routes[stage - 1], first.Sample.RouteId);
    }

    [Fact]
    public void A_stage_past_the_last_gives_no_samples()
    {
        Assert.Empty(RecordingStages.From(Recording.Scandia, 7));
    }
}
