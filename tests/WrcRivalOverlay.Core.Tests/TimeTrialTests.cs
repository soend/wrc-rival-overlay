using System.Globalization;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Rivals;
using WrcRivalOverlay.Core.Stages;
using WrcRivalOverlay.Core.Telemetry;
using WrcRivalOverlay.Core.Tower;
using WrcRivalOverlay.Plugin.Logic;
using WrcRivalOverlay.Replay;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>
/// Time Trial against friends, on the Bergsøytjønn fixtures: route 98, WRC2, dry. The friends board, fastest first:
/// Rival01 3:55.717, Driver 4:00.083, Rival19 4:02.754, Rival20 4:04.095, Rival04 4:04.179 and
/// Rival07 4:17.119. The recorded run is an older, slower one by the Driver: splits of 79.590, 48.827, 65.446 and
/// 62.100 for 4:15.963. The expected gaps below are worked out by hand from the board's splits.
/// </summary>
public sealed class TimeTrialTests : IDisposable
{
    private const int Route = 98;
    private const int Wrc2 = 21;

    private readonly FakeClock _clock = new();
    private readonly FakeTransport _transport;
    private readonly RaceNetClient _client;
    private readonly TowerSettings _settings = new();
    private readonly RivalTower _tower;
    private readonly List<OverlayState> _states = new();

    public TimeTrialTests()
    {
        _transport = new FakeTransport(_clock, Fixtures.TimeTrialFolder);
        _client = new RaceNetClient(_transport, new FakeTokens(), _clock);
        _tower = new RivalTower(_client, new StageIdentifier(_client), _clock, () => _settings, "Driver");
        _tower.StateChanged += _states.Add;
    }

    public void Dispose() => _tower.Dispose();

    private static Board FriendsBoard() => Board.Parse(File.ReadAllText(Path.Combine(Fixtures.TimeTrialFolder, "friends-98-21-dry.json")));

    private static Board Without(Board board, Func<BoardEntry, bool> drop) => new(board.Entries.Where(e => !drop(e)).ToList());

    private static readonly Lazy<IReadOnlyList<RecordedSample>> Recorded = new(() => RecordingReader.ReadFile(Fixtures.TimeTrialRecording).ToList());

    /// <summary>Plays the recorded run through the tower at its recorded pace.</summary>
    private void DriveRecording()
    {
        var start = _clock.UtcNow;
        foreach (var recorded in Recorded.Value)
        {
            var due = start + TimeSpan.FromSeconds(recorded.RecordingSeconds);
            if (due > _clock.UtcNow)
                _clock.Advance(due - _clock.UtcNow);
            _tower.Push(recorded.Sample);
        }
    }

    private OverlayState ShownAt(int splitsDone) => _states.Last(s => s.Stage?.SplitsDone == splitsDone);

    private void AssertRoute(string name, bool wet, bool everyone)
    {
        var route = _tower.Status.TimeTrial!;
        Assert.Equal(name, route.RouteName);
        Assert.Equal(wet, route.Wet);
        Assert.Equal(everyone, route.Everyone);
    }

    private static string[] Describe(OverlayState state) =>
        state.Rows!.Select(r => r.IsDriver
            ? $"P{r.Position} {r.Name} {r.StageTimeMs?.ToString(CultureInfo.InvariantCulture) ?? "-"}"
            : $"P{r.Position} {r.Name} {r.StageGapMs?.ToString(CultureInfo.InvariantCulture) ?? "-"}").ToArray();

    private static string Line(OverlayState state) =>
        state.PositionLine == null ? "none" : $"P{state.PositionLine.Position} of {state.PositionLine.OutOf}, best P{state.PositionLine.GoingIn}";

    // ---- RaceNet

    [Fact]
    public async Task The_friends_board_lists_every_friend_with_splits_that_sum_to_the_time()
    {
        var board = await _client.GetFriendsBoardAsync(Route, Wrc2, wet: false);

        Assert.True(board.IsSuccess);
        Assert.Equal(new[] { "Rival01", "Driver", "Rival19", "Rival20", "Rival04", "Rival07" },
            board.Value!.Entries.Select(e => e.DisplayName));
        Assert.Equal("Driver", board.Value.Entries.Single(e => e.IsPlayerEntry).DisplayName);
        Assert.All(board.Value.Entries, e =>
        {
            Assert.Equal(4, e.Splits!.Count);
            Assert.Equal(e.TimeMs, e.Splits.Sum());
        });
        // Rival07 carries a 10 s penalty, and it is inside the splits as well as the time.
        Assert.Equal(10_000, board.Value.Entries[5].TimePenaltyMs);
        Assert.Equal(new long[] { 75_110, 47_170, 62_131, 51_306 }, board.Value.Entries[0].Splits);
        Assert.Equal(Paths.FriendsBoard(Route, Wrc2), Assert.Single(_transport.Sent).Path);
    }

    [Fact]
    public async Task A_board_nobody_is_on_answers_with_no_content_and_reads_as_empty()
    {
        _transport.Script(Paths.FriendsBoard(Route, Wrc2, wet: true), () => new RaceNetResponse(204, ""));

        var board = await _client.GetFriendsBoardAsync(Route, Wrc2, wet: true);

        Assert.True(board.IsSuccess);
        Assert.Empty(board.Value!.Entries);
    }

    [Fact]
    public async Task No_content_is_still_unreadable_for_a_call_that_must_have_a_body()
    {
        _transport.Script(Paths.RouteNames, () => new RaceNetResponse(204, ""));

        var names = await _client.GetRouteNamesAsync();

        Assert.Equal(RaceNetFailure.Malformed, names.Failure);
    }

    [Fact]
    public async Task The_friends_board_is_held_for_two_minutes_and_asked_again_once_forgotten()
    {
        await _client.GetFriendsBoardAsync(Route, Wrc2, wet: false);
        _clock.Advance(TimeSpan.FromSeconds(119));
        await _client.GetFriendsBoardAsync(Route, Wrc2, wet: false);
        Assert.Equal(1, _transport.CountTo(Paths.FriendsBoard(Route, Wrc2)));

        _client.ForgetTimeTrialBoards(Route, Wrc2, wet: false);
        await _client.GetFriendsBoardAsync(Route, Wrc2, wet: false);
        Assert.Equal(2, _transport.CountTo(Paths.FriendsBoard(Route, Wrc2)));

        _clock.Advance(TimeSpan.FromSeconds(121));
        await _client.GetFriendsBoardAsync(Route, Wrc2, wet: false);
        Assert.Equal(3, _transport.CountTo(Paths.FriendsBoard(Route, Wrc2)));
    }

    [Fact]
    public async Task Route_names_come_from_the_values_call()
    {
        var names = await _client.GetRouteNamesAsync();

        Assert.Equal("Bergsøytjønn", names.Value!.Find(Route));
        Assert.Equal("Raztoka", names.Value.Find(370));
        Assert.Null(names.Value.Find(999_999));
    }

    // ---- Picking rivals

    [Fact]
    public void Rivals_are_the_friends_nearest_the_Drivers_best_with_the_slower_side_filling_in()
    {
        // The Driver is second, so one friend is faster and three of the four slower ones make up the four.
        var rivals = RivalSelection.PickOnTimeTrialBoard(FriendsBoard(), rivalsPerSide: 2);

        Assert.Equal(new[] { "Rival01", "Rival19", "Rival20", "Rival04" }, rivals.Select(r => r.DisplayName));
        Assert.Equal(new long[] { 235_717, 242_754, 244_095, 244_179 }, rivals.Select(r => r.StageTimeMs));
        Assert.All(rivals, r => Assert.Equal(0, r.GoingInTimeMs));
    }

    [Fact]
    public void One_rival_per_side_takes_the_friend_just_ahead_and_the_one_just_behind()
    {
        var rivals = RivalSelection.PickOnTimeTrialBoard(FriendsBoard(), rivalsPerSide: 1);

        Assert.Equal(new[] { "Rival01", "Rival19" }, rivals.Select(r => r.DisplayName));
    }

    [Fact]
    public void A_Driver_with_no_time_on_the_board_gets_the_slowest_friends()
    {
        var board = Without(FriendsBoard(), e => e.IsPlayerEntry);

        var rivals = RivalSelection.PickOnTimeTrialBoard(board, rivalsPerSide: 2);

        Assert.Equal(new[] { "Rival19", "Rival20", "Rival04", "Rival07" }, rivals.Select(r => r.DisplayName));
    }

    [Fact]
    public void A_friend_whose_entry_has_no_splits_is_skipped()
    {
        var saved = FriendsBoard();
        var board = new Board(saved.Entries.Select(e => e.DisplayName != "Rival19" ? e
            : new BoardEntry(e.DisplayName, e.WrcPlayerId, e.LeaderboardId, e.Rank, e.TimeMs, e.TimeAccumulatedMs, e.TimePenaltyMs, false)).ToList());

        var rivals = RivalSelection.PickOnTimeTrialBoard(board, rivalsPerSide: 2);

        Assert.Equal(new[] { "Rival01", "Rival20", "Rival04", "Rival07" }, rivals.Select(r => r.DisplayName));
    }

    [Fact]
    public void A_board_with_only_the_Driver_gives_no_rivals()
    {
        Assert.Empty(RivalSelection.PickOnTimeTrialBoard(Without(FriendsBoard(), e => !e.IsPlayerEntry), rivalsPerSide: 2));
        Assert.Empty(RivalSelection.PickOnTimeTrialBoard(new Board(Array.Empty<BoardEntry>()), rivalsPerSide: 2));
    }

    // ---- Position line

    [Fact]
    public void The_position_line_places_the_run_among_the_friends_best_times()
    {
        var board = FriendsBoard();
        var rivals = RivalSelection.PickOnTimeTrialBoard(board, 2);
        var comparison = new StageComparison(rivals, RivalSelection.SplitsOn(board), 4, 0);

        var before = Field.TimeTrial(board).Line(comparison)!;
        Assert.Equal((2, 2, 6), (before.Position, before.GoingIn, before.OutOf));

        // 70.000 at the first split is 5.110 up on the fastest friend, so the run is heading for first.
        comparison.SplitCrossed(70_000);
        var ahead = Field.TimeTrial(board).Line(comparison)!;
        Assert.Equal((1, 2, 6), (ahead.Position, ahead.GoingIn, ahead.OutOf));

        // A finish between Rival20 and Rival04 is fourth: three friends are faster, and the Driver's own best does not count.
        comparison.Finished(244_100);
        Assert.Equal(4, Field.TimeTrial(board).Line(comparison)!.Position);
    }

    [Fact]
    public void Without_a_best_of_the_Drivers_own_the_line_waits_for_the_first_split()
    {
        var board = Without(FriendsBoard(), e => e.IsPlayerEntry);
        var comparison = new StageComparison(RivalSelection.PickOnTimeTrialBoard(board, 2), RivalSelection.SplitsOn(board), 4, 0);

        Assert.Null(Field.TimeTrial(board).Line(comparison));

        comparison.SplitCrossed(79_590);
        var line = Field.TimeTrial(board).Line(comparison)!;
        Assert.Null(line.GoingIn);
        Assert.Equal(6, line.OutOf);
    }

    // ---- The tower on the recorded run

    [Fact]
    public void The_recorded_run_shows_the_gap_to_each_friend_at_every_split()
    {
        DriveRecording();

        Assert.Equal(new[] { "P1 Rival01 -", "P2 Driver -", "P3 Rival19 -", "P4 Rival20 -", "P5 Rival04 -" }, Describe(ShownAt(0)));
        Assert.Equal(new[] { "P1 Rival01 4480", "P2 Rival04 3331", "P3 Rival19 2221", "P4 Rival20 1719", "P5 Driver 79590" }, Describe(ShownAt(1)));
        Assert.Equal(new[] { "P1 Rival01 6137", "P2 Rival04 3451", "P3 Rival19 2943", "P4 Rival20 2647", "P5 Driver 128417" }, Describe(ShownAt(2)));
        Assert.Equal(new[] { "P1 Rival01 9452", "P2 Rival04 3775", "P3 Rival19 3605", "P4 Rival20 3087", "P5 Driver 193863" }, Describe(ShownAt(3)));
        Assert.Equal(new[] { "P1 Rival01 20246", "P2 Rival19 13209", "P3 Rival20 11868", "P4 Rival04 11784", "P5 Driver 255963" }, Describe(ShownAt(4)));

        Assert.Equal(OverlayPhase.BeforeFirstSplit, ShownAt(0).Phase);
        Assert.Equal(OverlayPhase.Running, ShownAt(2).Phase);
        Assert.Equal(OverlayPhase.Finished, ShownAt(4).Phase);
    }

    [Fact]
    public void The_recorded_run_is_on_pace_for_fifth_of_six_from_the_first_split()
    {
        DriveRecording();

        Assert.Equal("P2 of 6, best P2", Line(ShownAt(0)));
        foreach (var k in new[] { 1, 2, 3, 4 })
            Assert.Equal("P5 of 6, best P2", Line(ShownAt(k)));
    }

    [Fact]
    public void The_state_says_it_is_a_time_trial_and_carries_the_stage_name()
    {
        DriveRecording();

        var json = JObject.Parse(ShownAt(4).ToJson());
        Assert.Equal("time-trial", (string?)json["mode"]);
        Assert.Equal("TT Bergsøytjønn", (string?)json["stage"]!["label"]);
        Assert.Equal(4, (int)json["stage"]!["splitsTotal"]!);
        Assert.Equal(6, (int)json["positionLine"]!["outOf"]!);
        Assert.Equal(TowerStatusKind.Matched, _tower.Status.Kind);
        AssertRoute("Bergsøytjønn", wet: false, everyone: false);
        Assert.Equal(new[] { "Rival01", "Rival19", "Rival20", "Rival04" }, _tower.Status.Rivals);
    }

    [Fact]
    public void A_time_trial_state_has_no_order_even_with_stage_order_chosen()
    {
        _settings.TowerOrder = WrcRivalOverlay.Core.Gaps.TowerOrder.StageTime;
        DriveRecording();

        Assert.Null(JObject.Parse(ShownAt(4).ToJson())["order"]);
    }

    [Fact]
    public void A_club_rally_state_still_has_no_mode()
    {
        var state = new OverlayState(OverlayPhase.Running, OverlaySource.Live, new OverlayStage("SS1", 4, 1),
            new[] { OverlayRow.Driver(1, "Driver", 1000) }, new OverlayPositionLine(1, null), 1, OverlayAppearance.Default);

        var json = JObject.Parse(state.ToJson());
        Assert.Null(json["mode"]);
        Assert.Null(json["positionLine"]!["outOf"]);
    }

    [Fact]
    public void The_run_asks_RaceNet_twice_and_the_tower_hides_after_the_result_hold()
    {
        DriveRecording();

        Assert.Equal(new[] { Paths.FriendsBoard(Route, Wrc2), Paths.RouteNames }, _transport.Sent.Select(r => r.Path));

        _clock.Advance(TimeSpan.FromSeconds(16));
        _tower.Refresh();
        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
    }

    [Fact]
    public void The_next_run_asks_for_the_board_again_because_the_finish_may_be_a_new_best()
    {
        DriveRecording();
        var restart = new SyntheticRun(previousSplit: 0, gameMode: TelemetrySample.TimeTrialMode, session: 999_999, routeId: Route);

        _tower.Push(restart.Next(progress: 0));

        Assert.Equal(2, _transport.CountTo(Paths.FriendsBoard(Route, Wrc2)));
        // The name is already known, so the header has it from the first sample.
        Assert.Equal(1, _transport.CountTo(Paths.RouteNames));
        Assert.Equal("TT Bergsøytjønn", _tower.State.Stage!.Label);
    }

    [Fact]
    public void A_restart_before_the_finish_uses_the_board_already_held()
    {
        var first = new SyntheticRun(previousSplit: 0, gameMode: TelemetrySample.TimeTrialMode, session: 1, routeId: Route);
        _tower.Push(first.Next(progress: 0));
        _tower.Push(first.Next(progress: 0.1, status: 3));
        Assert.Equal(OverlayPhase.Hidden, _tower.State.Phase);
        Assert.Equal(TowerStatusKind.Retired, _tower.Status.Kind);

        var second = new SyntheticRun(previousSplit: 0, gameMode: TelemetrySample.TimeTrialMode, session: 2, routeId: Route);
        _tower.Push(second.Next(progress: 0));

        Assert.Equal(OverlayPhase.BeforeFirstSplit, _tower.State.Phase);
        Assert.Equal(1, _transport.CountTo(Paths.FriendsBoard(Route, Wrc2)));
    }

    // ---- Settings and the cases with nothing to show

    [Fact]
    public void With_the_time_trial_tower_off_nothing_shows_and_RaceNet_is_not_asked()
    {
        _settings.TimeTrialOn = false;

        DriveRecording();

        Assert.All(_states, s => Assert.Equal(OverlayPhase.Hidden, s.Phase));
        Assert.Empty(_transport.Sent);
        Assert.Equal(TowerStatusKind.NotInClubStage, _tower.Status.Kind);
    }

    [Fact]
    public void The_wet_setting_asks_for_the_wet_board_and_an_empty_one_gives_the_reason()
    {
        _settings.TimeTrialWet = true;
        _transport.Script(Paths.FriendsBoard(Route, Wrc2, wet: true), () => new RaceNetResponse(204, ""));

        DriveRecording();

        Assert.All(_states, s => Assert.Equal(OverlayPhase.Hidden, s.Phase));
        Assert.Equal(TowerStatusKind.NoFriendTimes, _tower.Status.Kind);
        AssertRoute("Bergsøytjønn", wet: true, everyone: false);
        Assert.Equal(0, _transport.CountTo(Paths.FriendsBoard(Route, Wrc2)));
    }

    [Fact]
    public async Task A_failed_board_gives_a_RaceNet_error_and_no_tower()
    {
        _transport.Script(Paths.FriendsBoard(Route, Wrc2), () => new RaceNetResponse(500, ""));
        _clock.HoldWaits = true;
        var run = new SyntheticRun(previousSplit: 0, gameMode: TelemetrySample.TimeTrialMode, session: 1, routeId: Route);

        _tower.Push(run.Next(progress: 0));
        // The finish ends the retrying, and the failure then lands from the background.
        var loading = _tower.Pending;
        _tower.Push(run.Next(progress: 1.001, status: 1, resultTime: 255.963));
        await loading;

        Assert.All(_states, s => Assert.Equal(OverlayPhase.Hidden, s.Phase));
        Assert.Equal(TowerStatusKind.RaceNetError, _tower.Status.Kind);
        Assert.Equal("RaceNet answered 500", _tower.Status.Error);
    }

    [Fact]
    public async Task Disposing_the_tower_stops_a_load_that_is_waiting_to_retry()
    {
        _transport.Script(Paths.FriendsBoard(Route, Wrc2), () => new RaceNetResponse(500, ""));
        _clock.HoldWaits = true;
        var run = new SyntheticRun(previousSplit: 0, gameMode: TelemetrySample.TimeTrialMode, session: 1, routeId: Route);
        _tower.Push(run.Next(progress: 0));
        var loading = _tower.Pending;
        Assert.False(loading.IsCompleted);

        _tower.Dispose();
        await loading.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, _transport.CountTo(Paths.FriendsBoard(Route, Wrc2)));
    }

    [Fact]
    public void A_blank_route_is_not_a_time_trial_even_though_a_blank_game_mode_reads_as_one()
    {
        _tower.Push(new TelemetrySample { PacketUid = 1, SessionStartUid = 1 });

        Assert.Empty(_transport.Sent);
        Assert.Equal(TowerStatusKind.NotInClubStage, _tower.Status.Kind);
    }

    [Fact]
    public void Plugin_settings_carry_the_time_trial_switch_and_surface_to_the_tower()
    {
        var defaults = new PluginSettings().ToTowerSettings();
        Assert.True(defaults.TimeTrialOn);
        Assert.False(defaults.TimeTrialWet);

        var changed = new PluginSettings { TimeTrialOn = false, TimeTrialWet = true }.Normalized().ToTowerSettings();
        Assert.False(changed.TimeTrialOn);
        Assert.True(changed.TimeTrialWet);
    }

    // ---- Replay host

    [Fact]
    public async Task The_replay_host_plays_a_time_trial_folder_that_holds_no_club()
    {
        var options = new ReplayOptions(Fixtures.TimeTrialRecording, Fixtures.TimeTrialFolder) { Port = 0, Speed = 400 };
        using var replay = ReplaySession.Start(options);
        Assert.Null(replay.Rally);
        using var http = new HttpClient();
        using var events = await EventStreamReader.OpenAsync(http, new Uri($"http://127.0.0.1:{replay.Port}/events"));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var playing = replay.PlayAsync(stop.Token);

        JObject state;
        do
            state = JObject.Parse(await events.NextStateAsync(TimeSpan.FromSeconds(10)));
        while ((string?)state["phase"] != "finished");
        stop.Cancel();
        try { await playing; } catch (OperationCanceledException) { }

        Assert.Equal("time-trial", (string?)state["mode"]);
        Assert.Equal(new[] { "Rival01", "Rival19", "Rival20", "Rival04", "Driver" }, state["rows"]!.Select(r => (string?)r["name"]));
        Assert.Equal(new long?[] { 20_246, 13_209, 11_868, 11_784, null }, state["rows"]!.Select(r => (long?)r["stageGapMs"]));
        Assert.Equal(5, (int)state["positionLine"]!["position"]!);
    }
}
