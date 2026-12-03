using WrcRivalOverlay.Replay;

namespace WrcRivalOverlay.Core.Tests;

public class LiveFixturesTests
{
    [Fact]
    public void Finds_the_saved_rally_and_the_Driver_on_its_boards()
    {
        var rally = LiveFixtures.Apply(new FixtureTransport(Fixtures.RaceNetFolder), 1);

        Assert.Equal(LiveScandia.ClubId, rally.ClubId);
        Assert.Equal(LiveScandia.RallyId, rally.RallyId);
        Assert.Equal(LiveScandia.Leaderboards, rally.Leaderboards);
        Assert.Equal("Driver", rally.DriverName);
    }

    [Fact]
    public void Keeps_the_Driver_on_the_boards_before_the_chosen_stage()
    {
        var transport = new FixtureTransport(Fixtures.RaceNetFolder);

        LiveFixtures.Apply(transport, 3);

        Assert.DoesNotContain(transport.Overrides.Keys, p => p.Contains(LiveScandia.Leaderboards[1]));
        Assert.Contains(transport.Overrides.Keys, p => p.Contains(LiveScandia.Leaderboards[2]));
        Assert.Contains(transport.Overrides.Keys, p => p.Contains(LiveScandia.Leaderboards[5]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public void Refuses_a_stage_the_rally_does_not_have(int stage)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LiveFixtures.Apply(new FixtureTransport(Fixtures.RaceNetFolder), stage));
    }
}
