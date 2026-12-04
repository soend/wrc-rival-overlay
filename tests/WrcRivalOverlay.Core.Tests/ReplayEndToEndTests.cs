using WrcRivalOverlay.Replay;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>The replay host started in-process with the Scandia recording and fixtures.</summary>
public class ReplayEndToEndTests
{
    private static readonly string Scandia = Path.Combine(Fixtures.RepoRoot, "fixtures", "rally-scandia-2026-10");

    [Fact]
    public void A_port_already_in_use_stops_the_replay_with_the_reason()
    {
        var options = new ReplayOptions(Path.Combine(Scandia, "recording", "samples.csv.gz"), Path.Combine(Scandia, "racenet")) { Port = 0 };
        using var first = ReplaySession.Start(options);

        var e = Assert.Throws<IOException>(() => ReplaySession.Start(options with { Port = first.Port }));

        Assert.StartsWith($"The overlay page could not be served on port {first.Port}: ", e.Message);
    }
}
