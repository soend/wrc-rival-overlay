using System.Globalization;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Stages;
using WrcRivalOverlay.Core.Telemetry;
using WrcRivalOverlay.Core.Tower;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>
/// The standings board between club rally stages, on a made-up run of SS2 Ljosdalstjønn as in
/// <see cref="RivalTowerTests"/>. RaceNet answers as it did before SS2, so its SS2 boards do not list the Driver yet.
/// After SS2 the Driver is 4th at 13:47.351, behind Rival12 13:38.496, Rival07 13:43.369 and Rival19 13:45.442.
/// </summary>
public sealed class StandingsBoardTests : IDisposable
{
    private static readonly double[] DriverSplits = { 69.612, 82.429, 107.387, 71.645 };
    private const double DriverResult = 331.073;
    private const string Location = "Rally Scandia";

    private readonly FakeClock _clock = new();
    private readonly FakeTransport _transport;
    private readonly TowerSettings _settings = new() { StandingsOn = true, StandingsRows = 3, ResultHold = TimeSpan.FromSeconds(5) };
    private readonly RivalTower _tower;
    private readonly SyntheticRun _run = new(previousSplit: 71.302, routeId: 95);

    public StandingsBoardTests()
    {
        _transport = new FakeTransport(_clock);
        LiveScandia.Before(_transport, 2);
        var client = new RaceNetClient(_transport, new FakeTokens(), _clock);
        _tower = new RivalTower(client, new StageIdentifier(client), _clock, () => _settings, () => "Driver");
    }

    public void Dispose() => _tower.Dispose();

    private void Push(IEnumerable<TelemetrySample> samples)
    {
        foreach (var sample in samples)
        {
            _clock.Advance(TimeSpan.FromSeconds(1.0 / 60));
            _tower.Push(sample);
        }
    }

    private void Push(TelemetrySample sample) => Push(new[] { sample });

    /// <summary>Drives SS2 to the finish and returns the time of the finish.</summary>
    private DateTimeOffset DriveSs2()
    {
        Push(_run.Next(progress: 0));
        for (var i = 1; i <= 3; i++)
            Push(_run.Drive(toProgress: i * 0.25 + 0.01, splitAt: i * 0.25, splitSeconds: DriverSplits[i - 1]));
        var finishedAt = _clock.UtcNow + TimeSpan.FromSeconds(1.0 / 60);
        Push(_run.Finish(DriverResult, DriverSplits[3]));
        return finishedAt;
    }

    private void After(DateTimeOffset at, double seconds)
    {
        _clock.Advance(at + TimeSpan.FromSeconds(seconds) - _clock.UtcNow);
        _tower.Refresh();
    }

    /// <summary>The club also has Rally Estonia open. Closes it, so Scandia is the club's only open rally.</summary>
    private void OnlyScandiaOpen()
    {
        var club = JObject.Parse(_transport.Bodies[Paths.Club]);
        foreach (var e in club["currentChampionship"]!["events"]!.Where(e => (string?)e["id"] != LiveScandia.RallyId))
            e["status"] = 2;
        _transport.Bodies[Paths.Club] = club.ToString();
    }

    /// <summary>Refreshes the tower and waits for the RaceNet calls that starts.</summary>
    private async Task RefreshAndWait()
    {
        _tower.Refresh();
        await _tower.Pending;
    }

    private static string[] Describe(OverlayState state) =>
        state.Standings!.Rows.Select(r => $"P{r.Position} {r.Name}{(r.IsDriver ? "*" : "")} {r.TimeMs.ToString(CultureInfo.InvariantCulture)} {r.GapMs?.ToString(CultureInfo.InvariantCulture) ?? "-"}").ToArray();

    [Fact]
    public void After_the_result_hold_the_rally_standings_replace_the_tower()
    {
        var finishedAt = DriveSs2();

        After(finishedAt, 4.9);
        Assert.Equal(OverlayPhase.Finished, _tower.State.Phase);

        After(finishedAt, 5.1);
        var state = _tower.State;
        Assert.Equal(OverlayPhase.Standings, state.Phase);
        Assert.Equal(OverlayStandingsOf.Rally, state.Standings!.Of);
        Assert.Equal(Location, state.Stage!.Label);
        Assert.Equal((6, 2), (state.Stage.SplitsTotal, state.Stage.SplitsDone));
        // The board does not list the Driver yet, so the Driver goes in at the total the tower worked out.
        Assert.Equal(new[]
        {
            "P1 Rival12 818496 -", "P2 Rival07 823369 4873", "P3 Rival19 825442 6946", "P4 Driver* 827351 8855",
        }, Describe(state));
    }

    [Fact]
    public void A_Driver_inside_the_top_rows_is_not_listed_twice()
    {
        _settings.StandingsRows = 5;
        var finishedAt = DriveSs2();

        After(finishedAt, 6);

        Assert.Equal(5, _tower.State.Standings!.Rows.Count);
        Assert.Single(_tower.State.Standings!.Rows, r => r.IsDriver);
    }

    [Fact]
    public void With_the_standings_off_the_tower_hides_after_the_hold_as_before()
    {
        _settings.StandingsOn = false;
        var finishedAt = DriveSs2();

        After(finishedAt, 6);

        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
    }

    [Fact]
    public void Always_show_keeps_the_finished_tower_up_when_there_are_no_standings()
    {
        _settings.StandingsOn = false;
        _settings.AlwaysShow = true;
        var finishedAt = DriveSs2();

        After(finishedAt, 3600);

        Assert.Equal(OverlayPhase.Finished, _tower.State.Phase);
    }

    [Fact]
    public void With_always_show_the_standings_still_take_over_after_the_hold()
    {
        _settings.AlwaysShow = true;
        var finishedAt = DriveSs2();

        After(finishedAt, 6);

        Assert.Equal(OverlayPhase.Standings, _tower.State.Phase);
    }

    [Fact]
    public void The_next_stage_puts_the_standings_away()
    {
        var finishedAt = DriveSs2();
        After(finishedAt, 6);
        Assert.Equal(OverlayPhase.Standings, _tower.State.Phase);

        LiveScandia.Before(_transport, 3);
        Push(new SyntheticRun(previousSplit: 71.645, session: 2, routeId: 88).Next(progress: 0));

        Assert.Equal(OverlayPhase.BeforeFirstSplit, _tower.State.Phase);
        Assert.Equal("SS3 Russvatn", _tower.State.Stage!.Label);
    }

    [Fact]
    public void A_retirement_shows_the_standings_going_into_the_stage_at_once()
    {
        Push(_run.Next(progress: 0));
        Push(_run.Drive(toProgress: 0.26, splitAt: 0.25, splitSeconds: DriverSplits[0]));

        Push(_run.Next(progress: 0.3, status: 4));

        var state = _tower.State;
        Assert.Equal(OverlayPhase.Standings, state.Phase);
        Assert.Equal(1, state.Stage!.SplitsDone);
        Assert.Equal(new[]
        {
            "P1 Rival12 487750 -", "P2 Rival07 491377 3627", "P3 Rival19 491743 3993", "P5 Driver* 496278 8528",
        }, Describe(state));
    }

    [Fact]
    public async Task The_standings_are_fetched_again_every_minute_while_they_show()
    {
        var finishedAt = DriveSs2();
        var path = Paths.Board(LiveScandia.Leaderboards[1], cumulative: true);
        await _tower.Pending;
        After(finishedAt, 6);
        await _tower.Pending;
        var fetched = _transport.CountTo(path);
        // The first fetch went out just after the finish.

        _clock.Advance(TimeSpan.FromSeconds(50));
        await RefreshAndWait();
        Assert.Equal(fetched, _transport.CountTo(path));

        _clock.Advance(TimeSpan.FromSeconds(11));
        await RefreshAndWait();
        Assert.Equal(fetched + 1, _transport.CountTo(path));
    }

    [Fact]
    public async Task Before_any_stage_the_pinned_club_shows_the_standings_going_into_the_next_stage()
    {
        OnlyScandiaOpen();
        _settings.PinnedClubId = LiveScandia.ClubId;

        await RefreshAndWait();

        var state = _tower.State;
        Assert.Equal(OverlayPhase.Standings, state.Phase);
        Assert.Equal(OverlayStandingsOf.Rally, state.Standings!.Of);
        Assert.Equal(1, state.Stage!.SplitsDone);
        Assert.Equal("P5 Driver* 496278 8528", Describe(state)[3]);
    }

    [Fact]
    public async Task Before_the_first_stage_the_pinned_club_shows_the_first_stages_times()
    {
        LiveScandia.Before(_transport, 1);
        OnlyScandiaOpen();
        _settings.PinnedClubId = LiveScandia.ClubId;

        await RefreshAndWait();

        var state = _tower.State;
        Assert.Equal(OverlayStandingsOf.Stage, state.Standings!.Of);
        Assert.Equal("SS1 Tovsli", state.Stage!.Label);
        Assert.Equal(0, state.Stage.SplitsDone);
        Assert.Equal("P1 Rival12 487750 -", Describe(state)[0]);
        Assert.DoesNotContain(state.Standings.Rows, r => r.IsDriver);
    }

    [Fact]
    public async Task A_pinned_club_with_two_open_rallies_shows_nothing_until_one_is_matched()
    {
        _settings.PinnedClubId = LiveScandia.ClubId;

        await RefreshAndWait();

        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
    }

    [Fact]
    public void Without_a_pinned_club_nothing_shows_before_the_first_stage()
    {
        _tower.Refresh();

        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
        Assert.Empty(_transport.Sent);
    }

    [Fact]
    public async Task Unpinning_the_club_puts_its_standings_away()
    {
        OnlyScandiaOpen();
        _settings.PinnedClubId = LiveScandia.ClubId;
        await RefreshAndWait();
        Assert.Equal(OverlayPhase.Standings, _tower.State.Phase);

        _settings.PinnedClubId = null;
        await RefreshAndWait();

        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
    }

    [Fact]
    public void A_time_trial_run_puts_the_club_standings_away()
    {
        var finishedAt = DriveSs2();
        After(finishedAt, 6);

        // No Time Trial answers are set up, so RaceNet calls wait rather than retry forever.
        _clock.HoldWaits = true;
        Push(new SyntheticRun(previousSplit: 0, gameMode: TelemetrySample.TimeTrialMode, session: 2, routeId: 98).Next(progress: 0));
        Push(new SyntheticRun(previousSplit: 0, gameMode: 1, session: 3, routeId: 98).Next(progress: 0));

        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
    }
}
