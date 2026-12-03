using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Stages;
using WrcRivalOverlay.Core.Telemetry;
using WrcRivalOverlay.Core.Tower;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>Which state reaches the page: the live tower's or the test tower's, under "Tower on".</summary>
public sealed class OverlayFeedTests : IDisposable
{
    // The test tower's first step is published at once, and its waits never end, so each test sees that step.
    private readonly FakeClock _clock = new() { HoldWaits = true };
    private readonly TowerSettings _settings = new();
    private readonly RivalTower _tower;
    private readonly OverlayFeed _feed;
    private readonly List<OverlayState> _sent = new();
    private readonly List<bool> _test = new();

    public OverlayFeedTests()
    {
        var client = new RaceNetClient(new FakeTransport(_clock), new FakeTokens(), _clock);
        _tower = new RivalTower(client, new StageIdentifier(client), _clock, () => _settings, "Driver");
        _feed = new OverlayFeed(_tower, _clock, () => _settings);
        _feed.Changed += _sent.Add;
        _feed.TestTowerChanged += _test.Add;
    }

    public void Dispose() => _feed.Dispose();

    private static TelemetrySample Start(int session, int gameMode, bool shakedown = false) =>
        new() { PacketUid = session, SessionStartUid = session, GameMode = gameMode, Shakedown = shakedown, RouteId = 89, VehicleClassId = 21 };

    [Fact]
    public void The_test_tower_takes_over_until_it_is_stopped()
    {
        Assert.Equal(OverlaySource.Live, _feed.State.Source);

        _feed.ShowTestTower = true;

        Assert.Equal(OverlaySource.Test, _feed.State.Source);
        Assert.Equal(OverlaySource.Test, _sent.Last().Source);

        _feed.ShowTestTower = false;

        Assert.Equal(OverlaySource.Live, _feed.State.Source);
        Assert.Equal(new[] { true, false }, _test);
    }

    [Theory]
    [InlineData(TelemetrySample.ClubsMode)]
    [InlineData(TelemetrySample.TimeTrialMode)]
    public void A_run_the_tower_follows_turns_the_test_tower_off(int gameMode)
    {
        _feed.ShowTestTower = true;

        _tower.Push(Start(1, gameMode));

        Assert.False(_feed.ShowTestTower);
        Assert.Equal(OverlaySource.Live, _feed.State.Source);
        Assert.Equal(new[] { true, false }, _test);
    }

    [Fact]
    public void A_shakedown_or_a_Time_Trial_with_Time_Trial_off_leaves_the_test_tower_on()
    {
        _settings.TimeTrialOn = false;
        _feed.ShowTestTower = true;

        _tower.Push(Start(1, TelemetrySample.ClubsMode, shakedown: true));
        _tower.Push(Start(2, TelemetrySample.TimeTrialMode));

        Assert.True(_feed.ShowTestTower);
        Assert.Equal(new[] { true }, _test);
    }
}
