using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Stages;
using WrcRivalOverlay.Core.Telemetry;
using WrcRivalOverlay.Core.Tower;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>
/// The tower on made-up runs of SS2 Ljosdalstjønn (route 95, 4 splits), for what the recording does not have:
/// restarts, retirements, a pause, a penalty, late RaceNet data, other game modes and the settings.
/// RaceNet answers as it did before SS2. The Driver was 5th going in at 8:16.278 and the rivals are Rival19,
/// Rival13, Rival04 and Rival16. The Driver's split times are the real ones: 69.612, 82.429, 107.387, 71.645.
/// </summary>
public sealed class RivalTowerTests : IDisposable
{
    private static readonly double[] DriverSplits = { 69.612, 82.429, 107.387, 71.645 };
    private const double DriverResult = 331.073;

    private readonly FakeClock _clock = new();
    private readonly FakeTransport _transport;
    private readonly TowerSettings _settings = new();
    private readonly RivalTower _tower;
    private readonly List<OverlayState> _states = new();
    private readonly List<string> _log = new();
    private readonly SyntheticRun _run = new(previousSplit: 71.302, routeId: 95);

    public RivalTowerTests()
    {
        _transport = new FakeTransport(_clock);
        LiveScandia.Before(_transport, 2);
        var client = new RaceNetClient(_transport, new FakeTokens(), _clock);
        _tower = new RivalTower(client, new StageIdentifier(client), _clock, () => _settings, () => "Driver", _log.Add);
        _tower.StateChanged += _states.Add;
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

    /// <summary>Drives from the start up to just past split <paramref name="k"/>.</summary>
    private void DriveThrough(int k)
    {
        for (var i = 1; i <= k; i++)
            Push(_run.Drive(toProgress: i * 0.25 + 0.01, splitAt: i * 0.25, splitSeconds: DriverSplits[i - 1]));
    }

    private static string[] Names(OverlayState state) => state.Rows!.Select(r => r.Name).ToArray();

    [Fact]
    public void Before_the_first_split_the_tower_shows_the_going_in_gaps()
    {
        Push(_run.Next(progress: 0));

        var state = _tower.State;
        Assert.Equal(OverlayPhase.BeforeFirstSplit, state.Phase);
        Assert.Equal("SS2 Ljosdalstjønn", state.Stage!.Label);
        Assert.Equal(new[] { "P3 Rival19 - 4535", "P4 Rival13 - 3214", "P5 Driver -", "P6 Rival04 - -8356", "P7 Rival16 - -9708" },
            RivalTowerScandiaTests.Describe(state.Rows!));
        Assert.Equal(5, state.PositionLine!.Position);
        Assert.Equal(TowerStatusKind.Matched, _tower.Status.Kind);
        Assert.Equal(new[] { "Rival19", "Rival13", "Rival04", "Rival16" }, _tower.Status.Rivals);
    }

    [Fact]
    public void At_a_split_every_rival_is_compared()
    {
        Push(_run.Next(progress: 0));
        DriveThrough(1);

        // Rival19 70.191 at split 1, Rival13 71.665, Rival04 72.227, Rival16 73.539.
        Assert.Equal(new[]
        {
            "P3 Rival19 -579 3956", "P4 Rival13 -2053 1161", "P5 Driver 69612",
            "P6 Rival04 -2615 -10971", "P7 Rival16 -3927 -13635",
        }, RivalTowerScandiaTests.Describe(_tower.State.Rows!));
        Assert.Equal(OverlayPhase.Running, _tower.State.Phase);
        Assert.Equal(1, _tower.State.Stage!.SplitsDone);
    }

    [Fact]
    public void In_stage_order_the_tower_sorts_by_stage_gap_and_a_change_applies_at_once()
    {
        Push(_run.Next(progress: 0));
        DriveThrough(1);
        var line = _tower.State.PositionLine!.Position;

        _settings.TowerOrder = TowerOrder.StageTime;
        _tower.Refresh();

        // The Driver is fastest of all to split 1, so leads the stage order. Each row keeps its own rally place.
        Assert.Equal(new[]
        {
            "P5 Driver 69612", "P3 Rival19 -579 3956", "P4 Rival13 -2053 1161",
            "P6 Rival04 -2615 -10971", "P7 Rival16 -3927 -13635",
        }, RivalTowerScandiaTests.Describe(_tower.State.Rows!));
        Assert.Equal(line, _tower.State.PositionLine!.Position);
        Assert.Equal(OverlayOrder.Stage, _tower.State.Order);

        _settings.TowerOrder = TowerOrder.RallyTime;
        _tower.Refresh();

        Assert.Equal(new[] { "Rival19", "Rival13", "Driver", "Rival04", "Rival16" }, Names(_tower.State));
        Assert.Null(_tower.State.Order);
    }

    [Fact]
    public void A_restart_drops_the_Drivers_splits_and_starts_over()
    {
        Push(_run.Next(progress: 0));
        DriveThrough(2);
        var seq = _tower.State.SplitSeq;

        Push(_run.Restart(newSession: false, previousSplit: DriverSplits[1]));

        var state = _tower.State;
        Assert.Equal(OverlayPhase.BeforeFirstSplit, state.Phase);
        Assert.Equal(0, state.Stage!.SplitsDone);
        Assert.Null(state.Rows!.Single(r => r.IsDriver).StageTimeMs);
        Assert.Equal(seq, state.SplitSeq);

        // The rivals' splits are held from the first run, so all four show at once and nothing is fetched again.
        Assert.Equal(5, state.Rows!.Count);
        Assert.Equal(4, _transport.Sent.Count(r => r.Path.Contains("ghost")));

        DriveThrough(1);
        Assert.Equal(69_612, _tower.State.Rows!.Single(r => r.IsDriver).StageTimeMs);
        Assert.Equal(seq + 1, _tower.State.SplitSeq);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Retiring_hides_the_tower(int status)
    {
        Push(_run.Next(progress: 0));
        DriveThrough(2);

        Push(_run.Next(progress: 0.51, status: status));

        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
        Assert.Equal(TowerStatusKind.Retired, _tower.Status.Kind);
        Push(_run.Drive(toProgress: 0.8, splitAt: 0.75, splitSeconds: 107.387, status: status));
        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
    }

    [Fact]
    public void A_pause_publishes_nothing()
    {
        Push(_run.Next(progress: 0));
        DriveThrough(1);
        var published = _states.Count;

        Push(Enumerable.Range(0, 600).Select(_ => _run.Next(progress: 0.26, clockStep: 0)));

        Assert.Equal(published, _states.Count);
        Push(_run.Drive(toProgress: 0.51, splitAt: 0.5, splitSeconds: DriverSplits[1]));
        Assert.Equal(2, _tower.State.Stage!.SplitsDone);
    }

    [Fact]
    public void The_finish_shows_the_result_time_then_RaceNets_own_time_if_it_differs()
    {
        Push(_run.Next(progress: 0));
        DriveThrough(3);

        // Say RaceNet lists the Driver with a 10 second penalty by the time the Driver finishes.
        var board = JObject.Parse(Fixtures.Read("ss2-board-stage.json"));
        board["entries"]!.Single(e => (bool?)e["playerEntry"] == true)["time"] = "00:05:41.0730000";
        _transport.Bodies[Paths.Board(LiveScandia.Leaderboards[1], cumulative: false)] = board.ToString();
        var before = _states.Count;
        Push(_run.Finish(DriverResult, DriverSplits[3]));

        var finished = _states.Skip(before).ToList();
        Assert.All(finished, s => Assert.Equal(OverlayPhase.Finished, s.Phase));
        Assert.Equal(2, finished.Count);
        Assert.Equal("P3 Rival19 -2626 1909", RivalTowerScandiaTests.Describe(finished[0].Rows!)[0]);
        Assert.Equal(331_073, finished[0].Rows!.Single(r => r.IsDriver).StageTimeMs);
        Assert.Equal(new[] { "P3 Rival19 7374 11909" }, RivalTowerScandiaTests.Describe(finished[1].Rows!).Take(1));
        Assert.Equal(341_073, finished[1].Rows!.Single(r => r.IsDriver).StageTimeMs);
        Assert.Equal(finished[0].SplitSeq, finished[1].SplitSeq);
    }

    // ---- The log of split times

    [Fact]
    public void Each_split_time_from_the_game_is_logged_as_it_comes()
    {
        Push(_run.Next(progress: 0));
        DriveThrough(2);

        Assert.Equal(new[] { "SS2 Ljosdalstjønn: split time 1 from the game is 1:09.612", "SS2 Ljosdalstjønn: split time 2 from the game is 1:22.429" }, _log);
    }

    [Fact]
    public void At_the_finish_the_log_says_the_split_times_add_up_to_the_result()
    {
        Push(_run.Next(progress: 0));
        DriveThrough(3);
        Push(_run.Finish(DriverResult, DriverSplits[3]));

        Assert.Equal(new[]
        {
            "SS2 Ljosdalstjønn: split time 4 from the game is 1:11.645",
            "SS2 Ljosdalstjønn: finished in 5:31.073, and the game's 4 split times add up to it",
        }, _log.Skip(3));
    }

    [Fact]
    public void A_result_the_split_times_do_not_add_up_to_is_logged_as_a_warning()
    {
        Push(_run.Next(progress: 0));
        DriveThrough(3);
        Push(_run.Finish(DriverResult + 1.5, DriverSplits[3]));

        Assert.Equal("Warning: SS2 Ljosdalstjønn: the game's 4 split times add up to 5:31.073, but its result is 5:32.573", _log.Last());
    }

    [Fact]
    public void Fewer_split_times_than_RaceNet_has_splits_is_logged_as_a_warning()
    {
        Push(_run.Next(progress: 0));
        DriveThrough(1);
        // The game sends nothing at split 2, and split 3's time covers both.
        Push(_run.Drive(toProgress: 0.76, splitAt: 0.75, splitSeconds: DriverSplits[1] + DriverSplits[2]));
        Push(_run.Finish(DriverResult, DriverSplits[3]));

        Assert.Equal(new[]
        {
            "SS2 Ljosdalstjønn: finished in 5:31.073, and the game's 3 split times add up to it",
            "Warning: SS2 Ljosdalstjønn: the game sent 3 split times, but RaceNet has 4 splits for this stage",
        }, _log.TakeLast(2));
    }

    [Fact]
    public void A_run_the_tower_does_not_follow_logs_nothing()
    {
        var shakedown = new SyntheticRun(previousSplit: 0, shakedown: true);
        Push(shakedown.Next(progress: 0));
        Push(shakedown.Drive(toProgress: 0.3, splitAt: 0.25, splitSeconds: 60));
        Push(shakedown.Finish(resultSeconds: 240, lastSplitSeconds: 180));

        Assert.Empty(_log);
    }

    [Fact]
    public async Task While_saving_the_log_says_the_split_times_match_RaceNet()
    {
        _settings.SaveRaceNetData = true;

        FinishSS2Listed();
        await _tower.Pending;

        Assert.Equal("SS2 Ljosdalstjønn: your split times match RaceNet's", _log.Last());
    }

    [Fact]
    public async Task While_saving_split_times_that_differ_from_RaceNet_are_logged_as_a_warning()
    {
        _settings.SaveRaceNetData = true;
        var splits = JObject.Parse(Fixtures.Read("ss2-splits-driverId.json"));
        splits["data"]!["player"]!["performanceAnalysisMetadata"]!["sectorTimes"]![1] = "01:22:679";
        _transport.Bodies[DriverSplitsPath] = splits.ToString();

        FinishSS2Listed();
        await _tower.Pending;

        Assert.Equal("Warning: SS2 Ljosdalstjønn: your split times differ from RaceNet's. The game: 1:09.612, 1:22.429, 1:47.387, 1:11.645. " +
            "RaceNet: 1:09.612, 1:22.679, 1:47.387, 1:11.645", _log.Last());
    }

    [Fact]
    public void Without_saving_RaceNet_is_not_compared()
    {
        FinishSS2Listed();

        Assert.DoesNotContain(_log, l => l.Contains("RaceNet's"));
    }

    // ---- Saving RaceNet data

    private static string StageBoard => Paths.Board(LiveScandia.Leaderboards[1], cumulative: false);

    private static string DriverSplitsPath => Paths.Splits(LiveScandia.Leaderboards[1], "driverId");

    /// <summary>Drives SS2 to the finish, with RaceNet listing the Driver's result by then.</summary>
    private void FinishSS2Listed()
    {
        Push(_run.Next(progress: 0));
        DriveThrough(3);
        _transport.Bodies[StageBoard] = Fixtures.Read("ss2-board-stage.json");
        Push(_run.Finish(DriverResult, DriverSplits[3]));
    }

    [Fact]
    public void While_saving_the_Drivers_own_splits_are_fetched_after_the_finish()
    {
        _settings.SaveRaceNetData = true;

        FinishSS2Listed();

        Assert.Equal(1, _transport.CountTo(DriverSplitsPath));
    }

    [Fact]
    public void Without_saving_the_Drivers_own_splits_are_not_fetched()
    {
        FinishSS2Listed();

        Assert.Equal(0, _transport.CountTo(DriverSplitsPath));
    }

    [Fact]
    public void While_saving_the_board_is_asked_again_every_30_seconds_until_it_lists_the_Driver()
    {
        _settings.SaveRaceNetData = true;
        var without = LiveScandia.WithoutDriver(Fixtures.Read("ss2-board-stage.json"));
        Push(_run.Next(progress: 0));
        DriveThrough(3);
        var asked = _transport.CountTo(StageBoard);
        _transport.Script(StageBoard, () => new RaceNetResponse(200, without), () => new RaceNetResponse(200, without));
        _transport.Bodies[StageBoard] = Fixtures.Read("ss2-board-stage.json");
        _clock.Delays.Clear();

        Push(_run.Finish(DriverResult, DriverSplits[3]));

        Assert.Equal(3, _transport.CountTo(StageBoard) - asked);
        Assert.Equal(1, _transport.CountTo(DriverSplitsPath));
        Assert.Equal(2, _clock.Delays.Count(d => d == TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void While_saving_the_board_is_asked_ten_more_times_at_most()
    {
        _settings.SaveRaceNetData = true;
        Push(_run.Next(progress: 0));
        DriveThrough(3);
        var asked = _transport.CountTo(StageBoard);

        Push(_run.Finish(DriverResult, DriverSplits[3]));

        Assert.Equal(11, _transport.CountTo(StageBoard) - asked);
        Assert.DoesNotContain(_transport.Sent, r => r.Path.Contains("WrcPlayerId=driverId"));
    }

    [Fact]
    public async Task While_saving_the_next_stage_starting_does_not_stop_the_Drivers_own_splits_being_fetched()
    {
        // Seen on Rally Japan: RaceNet listed SS1's result the second SS2 started, and the new run cancelled the fetch.
        _settings.SaveRaceNetData = true;
        Push(_run.Next(progress: 0));
        DriveThrough(3);
        _transport.Bodies[StageBoard] = LiveScandia.WithoutDriver(Fixtures.Read("ss2-board-stage.json"));
        _clock.HoldWaitsOf = TimeSpan.FromSeconds(30);
        Push(_run.Finish(DriverResult, DriverSplits[3]));

        _transport.Bodies[StageBoard] = Fixtures.Read("ss2-board-stage.json");
        Push(_run.Restart(newSession: true));
        _clock.HoldWaitsOf = null;
        _clock.ReleaseWaits();
        await _tower.Pending;

        Assert.Equal(1, _transport.CountTo(DriverSplitsPath));
        Assert.Contains("SS2 Ljosdalstjønn: your split times match RaceNet's", _log);
    }

    [Fact]
    public void The_result_hold_follows_the_setting()
    {
        _settings.ResultHold = TimeSpan.FromSeconds(5);
        Push(_run.Next(progress: 0));
        DriveThrough(3);
        // Push moves the clock on by one packet first. The RaceNet calls after the finish move it on a few seconds more.
        var finishedAt = _clock.UtcNow + TimeSpan.FromSeconds(1.0 / 60);
        Push(_run.Finish(DriverResult, DriverSplits[3]));

        _clock.Advance(finishedAt + TimeSpan.FromSeconds(4.9) - _clock.UtcNow);
        _tower.Refresh();
        Assert.Equal(OverlayPhase.Finished, _tower.State.Phase);

        _clock.Advance(TimeSpan.FromSeconds(0.2));
        _tower.Refresh();
        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
    }

    [Fact]
    public async Task Splits_arriving_mid_stage_show_the_tower_filled_for_the_splits_passed()
    {
        var ghosts = new TaskCompletionSource();
        _transport.OnRequest = path => path.Contains("ghost") ? ghosts.Task : Task.CompletedTask;
        Push(_run.Next(progress: 0));
        DriveThrough(2);
        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
        Assert.Equal(TowerStatusKind.Matched, _tower.Status.Kind);

        ghosts.SetResult();
        await _tower.Pending;

        // Rival19's splits came first, so he shows at once with his gap at split 2. The rest join at split 3.
        var state = _tower.State;
        Assert.Equal(OverlayPhase.Running, state.Phase);
        Assert.Equal(2, state.Stage!.SplitsDone);
        Assert.Equal(new[] { "P3 Rival19 134 4669", "P5 Driver 152041" }, RivalTowerScandiaTests.Describe(state.Rows!));

        Push(_run.Drive(toProgress: 0.76, splitAt: 0.75, splitSeconds: DriverSplits[2]));
        // Rival13's 1:30 penalty sits in his second split, so by split 3 he is last.
        Assert.Equal(new[] { "Rival19", "Driver", "Rival16", "Rival04", "Rival13" }, Names(_tower.State));
    }

    [Fact]
    public void Another_game_mode_keeps_the_tower_hidden_and_asks_RaceNet_nothing()
    {
        Push(new SyntheticRun(previousSplit: 0, gameMode: 3, routeId: 95).Next(progress: 0));

        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
        Assert.Equal(TowerStatusKind.NotInClubStage, _tower.Status.Kind);
        Assert.Empty(_transport.Sent);
    }

    [Fact]
    public void A_run_joined_part_way_keeps_the_tower_hidden_until_the_next_run()
    {
        _run.Next(progress: 0);
        Push(_run.Next(progress: 0.3));
        Push(_run.Drive(toProgress: 0.51, splitAt: 0.5, splitSeconds: DriverSplits[1]));

        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
        Assert.Equal(TowerStatusKind.NotInClubStage, _tower.Status.Kind);
        Assert.Empty(_transport.Sent);

        Push(_run.Restart(newSession: false));

        Assert.NotEmpty(_transport.Sent);
    }

    [Fact]
    public void A_shakedown_keeps_the_tower_hidden()
    {
        Push(new SyntheticRun(previousSplit: 0, shakedown: true, routeId: 95).Next(progress: 0));

        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
        Assert.Equal(TowerStatusKind.NotInClubStage, _tower.Status.Kind);
    }

    [Fact]
    public void A_route_no_open_rally_uses_gives_the_reason()
    {
        Push(new SyntheticRun(previousSplit: 0, routeId: 999).Next(progress: 0));

        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
        Assert.Equal(TowerStatusKind.NoOpenStageOnRoute, _tower.Status.Kind);
    }

    [Fact]
    public void Without_sign_in_the_status_says_so()
    {
        var client = new RaceNetClient(_transport, new FakeTokens { Current = null }, _clock);
        var tower = new RivalTower(client, new StageIdentifier(client), _clock, () => _settings, "Driver");

        tower.Push(_run.Next(progress: 0));

        Assert.Equal(OverlayPhase.Hidden, tower.State.Phase);
        Assert.Equal(TowerStatusKind.SignInNeeded, tower.Status.Kind);
    }

    [Fact]
    public void A_stage_nobody_has_finished_yet_gives_the_reason()
    {
        var empty = JObject.Parse(LiveScandia.WithoutDriver(Fixtures.Read("ss2-board-stage.json")));
        empty["entries"] = new JArray();
        _transport.Bodies[Paths.Board(LiveScandia.Leaderboards[1], cumulative: false)] = empty.ToString();

        Push(_run.Next(progress: 0));

        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
        Assert.Equal(TowerStatusKind.NoFinishersYet, _tower.Status.Kind);
    }

    [Fact]
    public void The_master_switch_hides_and_shows_the_tower_at_once()
    {
        Push(_run.Next(progress: 0));
        DriveThrough(1);

        _settings.TowerOn = false;
        _tower.Refresh();
        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);

        _settings.TowerOn = true;
        _tower.Refresh();
        Assert.Equal(OverlayPhase.Running, _tower.State.Phase);
    }

    [Fact]
    public void Appearance_changes_are_published_at_once()
    {
        Push(_run.Next(progress: 0));

        _settings.Appearance = new OverlayAppearance(OverlayCorner.BottomLeft, 10, 20, 1.5, "#000000", "#ffffff", "#ff00ff", 0.5);
        _tower.Refresh();

        Assert.Equal(OverlayCorner.BottomLeft, _tower.State.Appearance!.Corner);
    }

    [Fact]
    public void Rivals_per_side_sets_how_many_rivals_are_picked()
    {
        _settings.RivalsPerSide = 1;
        Push(_run.Next(progress: 0));
        DriveThrough(1);

        Assert.Equal(new[] { "Rival13", "Driver", "Rival04" }, Names(_tower.State));
    }

    // A stage that fits open rallies in two clubs: Scandia SS2 in Club 02, and SS2 of a made-up rally in Club 03.

    private const string AmbiguousNotice = "More than one club fits this stage.\nPin your club in WRC rival tower.";

    private void AddTieInClub3()
    {
        _transport.Bodies[Paths.ClubOf("10003")] = """
            { "clubID": "10003", "clubName": "Club 03", "currentChampionship": { "events": [
                { "id": "other", "status": 1, "eventSettings": { "vehicleClassID": 21, "location": "Other rally" },
                  "stages": [ { "leaderboardID": "otherSS1", "stageSettings": { "routeID": 50, "route": "Route 50" } },
                              { "leaderboardID": "otherSS2", "stageSettings": { "routeID": 95, "route": "Ljosdalstjønn" } } ] } ] } }
            """;
        _transport.Bodies[Paths.Board("otherSS1", false, clubId: "10003")] = """{ "entries": [], "isPlayerInLeaderboard": true, "next": null }""";
        _transport.Bodies[Paths.Board("otherSS2", false, clubId: "10003")] = """{ "entries": [], "isPlayerInLeaderboard": false, "next": null }""";
    }

    [Fact]
    public void An_ambiguous_stage_puts_a_notice_where_the_tower_would_be()
    {
        AddTieInClub3();

        Push(_run.Next(progress: 0));

        var state = _tower.State;
        Assert.Equal(TowerStatusKind.Ambiguous, _tower.Status.Kind);
        Assert.Equal(OverlayPhase.Hidden, state.Phase);
        Assert.Equal(AmbiguousNotice, state.Notice);
        Assert.Equal(_settings.Appearance.Corner, state.Appearance!.Corner);
        Assert.Null(state.Rows);
    }

    [Fact]
    public void The_notice_stays_while_the_stage_runs_and_goes_at_the_finish()
    {
        AddTieInClub3();
        Push(_run.Next(progress: 0));

        _clock.Advance(TimeSpan.FromMinutes(3));
        DriveThrough(3);
        Assert.Equal(AmbiguousNotice, _tower.State.Notice);

        Push(_run.Finish(DriverResult, DriverSplits[3]));
        Assert.Null(_tower.State.Notice);
        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
    }

    [Fact]
    public void The_notice_goes_at_a_retirement()
    {
        AddTieInClub3();
        Push(_run.Next(progress: 0));

        Push(_run.Drive(toProgress: 0.3, splitAt: 0.25, splitSeconds: DriverSplits[0], status: 3));

        Assert.Null(_tower.State.Notice);
    }

    [Fact]
    public async Task Pinning_a_club_mid_stage_shows_the_tower_at_once_with_the_splits_passed()
    {
        AddTieInClub3();
        Push(_run.Next(progress: 0));
        DriveThrough(2);
        Assert.Equal(AmbiguousNotice, _tower.State.Notice);

        _settings.PinnedClubId = "10002";
        _tower.Refresh();
        await _tower.Pending;

        var state = _tower.State;
        Assert.Null(state.Notice);
        Assert.Equal(OverlayPhase.Running, state.Phase);
        Assert.Equal("SS2 Ljosdalstjønn", state.Stage!.Label);
        Assert.Equal(2, state.Stage.SplitsDone);
        Assert.Equal(TowerStatusKind.Matched, _tower.Status.Kind);
    }

    [Fact]
    public async Task Pinning_another_club_mid_stage_searches_again_at_once()
    {
        Push(_run.Next(progress: 0));
        DriveThrough(1);
        Assert.Equal(OverlayPhase.Running, _tower.State.Phase);

        _settings.PinnedClubId = "10003";
        _tower.Refresh();
        await _tower.Pending;

        Assert.Equal(TowerStatusKind.NoOpenStageOnRoute, _tower.Status.Kind);
        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);

        _settings.PinnedClubId = null;
        _tower.Refresh();
        await _tower.Pending;

        Assert.Equal(OverlayPhase.Running, _tower.State.Phase);
        Assert.Equal(1, _tower.State.Stage!.SplitsDone);
    }

    [Fact]
    public async Task A_pin_changed_after_the_finish_waits_for_the_next_stage()
    {
        Push(_run.Next(progress: 0));
        DriveThrough(3);
        Push(_run.Finish(DriverResult, DriverSplits[3]));
        await _tower.Pending;
        var asked = _transport.Sent.Count;

        _settings.PinnedClubId = "10003";
        _tower.Refresh();

        Assert.Equal(asked, _transport.Sent.Count);
        Assert.Equal(OverlayPhase.Finished, _tower.State.Phase);
    }

    [Fact]
    public void A_setting_change_other_than_the_pin_does_not_search_again()
    {
        AddTieInClub3();
        Push(_run.Next(progress: 0));
        var asked = _transport.Sent.Count;

        _settings.RivalsPerSide = 3;
        _tower.Refresh();

        Assert.Equal(asked, _transport.Sent.Count);
        Assert.Equal(AmbiguousNotice, _tower.State.Notice);
    }

    [Fact]
    public void With_the_tower_off_there_is_no_notice()
    {
        AddTieInClub3();
        _settings.TowerOn = false;

        Push(_run.Next(progress: 0));

        Assert.Equal(TowerStatusKind.Ambiguous, _tower.Status.Kind);
        Assert.Null(_tower.State.Notice);
    }

    [Fact]
    public void A_matched_stage_has_no_notice()
    {
        Push(_run.Next(progress: 0));

        Assert.Null(_tower.State.Notice);
    }

    [Fact]
    public async Task Finishing_an_ambiguous_stage_learns_the_rally_from_the_board_that_lists_the_Driver()
    {
        AddTieInClub3();
        var client = new RaceNetClient(_transport, new FakeTokens(), _clock);
        var identifier = new StageIdentifier(client);
        using var tower = new RivalTower(client, identifier, _clock, () => _settings, "Driver");
        var learned = new List<PreviousRally>();
        identifier.PreviousRallyChanged += learned.Add;
        tower.Push(_run.Next(progress: 0));
        await tower.Pending;
        Assert.Equal(TowerStatusKind.Ambiguous, tower.Status.Kind);
        _transport.Bodies[Paths.Board("otherSS2", false, clubId: "10003")] = """{ "entries": [], "isPlayerInLeaderboard": true, "next": null }""";

        foreach (var sample in _run.Drive(toProgress: 0.99, splitAt: 0.25, splitSeconds: DriverSplits[0]).Append(_run.Finish(DriverResult, DriverSplits[3])))
        {
            _clock.Advance(TimeSpan.FromSeconds(1.0 / 60));
            tower.Push(sample);
        }
        await tower.Pending;

        var rally = Assert.Single(learned);
        Assert.Equal(("10003", "other"), (rally.ClubId, rally.RallyId));
    }

    [Fact]
    public async Task Finishing_an_ambiguous_stage_learns_nothing_while_no_board_lists_the_Driver()
    {
        AddTieInClub3();
        var client = new RaceNetClient(_transport, new FakeTokens(), _clock);
        var identifier = new StageIdentifier(client);
        using var tower = new RivalTower(client, identifier, _clock, () => _settings, "Driver");
        var learned = new List<PreviousRally>();
        identifier.PreviousRallyChanged += learned.Add;
        // Neither SS2 board lists the Driver yet.
        _transport.Bodies[Paths.Board(LiveScandia.Leaderboards[1], cumulative: false)] = """{ "entries": [], "isPlayerInLeaderboard": false, "next": null }""";

        foreach (var sample in new[] { _run.Next(progress: 0) }.Concat(_run.Drive(toProgress: 0.99, splitAt: 0.25, splitSeconds: DriverSplits[0])).Append(_run.Finish(DriverResult, DriverSplits[3])))
        {
            _clock.Advance(TimeSpan.FromSeconds(1.0 / 60));
            tower.Push(sample);
        }
        await tower.Pending;

        Assert.Empty(learned);
    }
}
