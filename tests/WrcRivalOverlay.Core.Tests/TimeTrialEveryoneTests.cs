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

namespace WrcRivalOverlay.Core.Tests;

/// <summary>
/// Time Trial against every player, on the Bergsøytjønn fixtures: route 98, WRC2, dry. RaceNet answers one page of 20
/// around the Driver's best: places 17 to 36 of 2,369, the Driver 27th at 4:00.083. Player19 and Player24 come without a
/// RaceNet id but with splits. The recorded run, 4:15.963, is slower than everyone on the page.
/// </summary>
public sealed class TimeTrialEveryoneTests : IDisposable
{
    private const int Route = 98;
    private const int Wrc2 = 21;
    private const int Wrc = 19;

    private readonly FakeClock _clock = new();
    private readonly FakeTransport _transport;
    private readonly RaceNetClient _client;
    private readonly TowerSettings _settings = new() { TimeTrialBoard = TimeTrialBoard.Everyone };
    private readonly RivalTower _tower;
    private readonly List<OverlayState> _states = new();

    public TimeTrialEveryoneTests()
    {
        _transport = new FakeTransport(_clock, Fixtures.TimeTrialFolder);
        _client = new RaceNetClient(_transport, new FakeTokens(), _clock);
        _tower = new RivalTower(_client, new StageIdentifier(_client), _clock, () => _settings, "Driver");
        _tower.StateChanged += _states.Add;
    }

    public void Dispose() => _tower.Dispose();

    private static Board Read(string file) =>
        Board.Parse(File.ReadAllText(Path.Combine(Fixtures.TimeTrialFolder, file))).WithStandInIds();

    private static Board AroundTheDriver() => Read("everyone-98-21-dry.json");

    /// <summary>The WRC class board, where the Driver has no time, so RaceNet answers with the top 20.</summary>
    private static Board TopTwenty() => Read("everyone-98-19-dry.json");

    private static readonly Lazy<IReadOnlyList<RecordedSample>> Recorded = new(() => RecordingReader.ReadFile(Fixtures.TimeTrialRecording).ToList());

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

    private static string Line(PositionLine? line) =>
        line == null ? "none" : $"P{line.Position} {line.Bound} of {line.OutOf}, best P{line.GoingIn}";

    // ---- RaceNet

    [Fact]
    public async Task The_board_of_everyone_is_one_page_of_20_around_the_Drivers_best()
    {
        var board = await _client.GetEveryoneBoardAsync(Route, Wrc2, wet: false);

        Assert.True(board.IsSuccess);
        Assert.Equal(Enumerable.Range(17, 20), board.Value!.Entries.Select(e => e.Rank));
        Assert.Equal(2369, board.Value.TotalEntrantCount);
        Assert.Equal(27, board.Value.Entries.Single(e => e.IsPlayerEntry).Rank);
        Assert.All(board.Value.Entries, e => Assert.Equal(e.TimeMs, e.Splits!.Sum()));
        Assert.Equal(Paths.EveryoneBoard(Route, Wrc2), Assert.Single(_transport.Sent).Path);
    }

    [Fact]
    public async Task An_entry_without_a_RaceNet_id_gets_one_made_from_its_place()
    {
        var board = (await _client.GetEveryoneBoardAsync(Route, Wrc2, wet: false)).Value!;

        Assert.Equal("rank19", board.Entries.Single(e => e.DisplayName == "Player19").WrcPlayerId);
        Assert.Equal("rank24", board.Entries.Single(e => e.DisplayName == "Player24").WrcPlayerId);
        Assert.Equal("player17", board.Entries[0].WrcPlayerId);
    }

    [Fact]
    public async Task Without_a_time_of_the_Drivers_own_RaceNet_answers_with_the_top_20()
    {
        _transport.Script(Paths.EveryoneBoard(Route, Wrc), () =>
            new RaceNetResponse(200, File.ReadAllText(Path.Combine(Fixtures.TimeTrialFolder, "everyone-98-19-dry.json"))));

        var board = (await _client.GetEveryoneBoardAsync(Route, Wrc, wet: false)).Value!;

        Assert.Equal(Enumerable.Range(1, 20), board.Entries.Select(e => e.Rank));
        Assert.DoesNotContain(board.Entries, e => e.IsPlayerEntry);
        Assert.Equal(4778, board.TotalEntrantCount);
    }

    [Fact]
    public async Task A_finish_drops_both_held_boards_for_the_stage()
    {
        await _client.GetEveryoneBoardAsync(Route, Wrc2, wet: false);
        await _client.GetFriendsBoardAsync(Route, Wrc2, wet: false);

        _client.ForgetTimeTrialBoards(Route, Wrc2, wet: false);
        await _client.GetEveryoneBoardAsync(Route, Wrc2, wet: false);
        await _client.GetFriendsBoardAsync(Route, Wrc2, wet: false);

        Assert.Equal(2, _transport.CountTo(Paths.EveryoneBoard(Route, Wrc2)));
        Assert.Equal(2, _transport.CountTo(Paths.FriendsBoard(Route, Wrc2)));
    }

    // ---- Picking rivals

    [Fact]
    public void Rivals_are_the_players_just_ahead_of_and_just_behind_the_Drivers_best()
    {
        var rivals = RivalSelection.PickOnTimeTrialBoard(AroundTheDriver(), rivalsPerSide: 2);

        Assert.Equal(new[] { "Player25", "Player26", "Player28", "Player29" }, rivals.Select(r => r.DisplayName));
    }

    [Fact]
    public void A_player_without_a_RaceNet_id_can_still_be_a_rival()
    {
        var rivals = RivalSelection.PickOnTimeTrialBoard(TopTwenty(), rivalsPerSide: 2);

        // The Driver has no time here, so counts as below everyone on the page. Player20 came without an id.
        Assert.Equal(new[] { "Player17", "Player18", "Player19", "Player20" }, rivals.Select(r => r.DisplayName));
    }

    // ---- Position line

    [Fact]
    public void The_position_line_counts_the_players_above_the_page()
    {
        var board = AroundTheDriver();
        var comparison = new StageComparison(RivalSelection.PickOnTimeTrialBoard(board, 2), RivalSelection.SplitsOn(board), 4, 0);

        Assert.Equal("P27 Exact of 2369, best P27", Line(Field.TimeTrial(board).Line(comparison)));

        // 3:59.700 is between Player25 at 3:59.671 and Player26 at 3:59.711.
        comparison.Finished(239_700);
        Assert.Equal("P26 Exact of 2369, best P27", Line(Field.TimeTrial(board).Line(comparison)));
    }

    [Fact]
    public void A_time_beyond_either_end_of_the_page_is_only_a_bound()
    {
        var board = AroundTheDriver();
        var faster = new StageComparison(RivalSelection.PickOnTimeTrialBoard(board, 2), RivalSelection.SplitsOn(board), 4, 0);
        var slower = new StageComparison(RivalSelection.PickOnTimeTrialBoard(board, 2), RivalSelection.SplitsOn(board), 4, 0);

        faster.Finished(230_000);
        slower.Finished(255_963);

        Assert.Equal("P17 OrBetter of 2369, best P27", Line(Field.TimeTrial(board).Line(faster)));
        Assert.Equal("P36 OrWorse of 2369, best P27", Line(Field.TimeTrial(board).Line(slower)));
    }

    [Fact]
    public void Without_a_time_of_the_Drivers_own_the_Driver_is_one_more_entrant()
    {
        var board = TopTwenty();
        var comparison = new StageComparison(RivalSelection.PickOnTimeTrialBoard(board, 2), RivalSelection.SplitsOn(board), 4, 0);

        Assert.Null(Field.TimeTrial(board).Line(comparison));

        comparison.Finished(229_000);
        Assert.Equal("P17 Exact of 4779, best P", Line(Field.TimeTrial(board).Line(comparison)));
    }

    // ---- The tower on the recorded run

    [Fact]
    public void The_rows_carry_the_players_places_on_the_whole_board()
    {
        DriveRecording();

        Assert.Equal(new[] { "P25 Player25 -", "P26 Player26 -", "P27 Driver -", "P28 Player28 -", "P29 Player29 -" }, Describe(ShownAt(0)));
        Assert.Equal(new[] { "P25 Player28 5004", "P26 Player26 3829", "P27 Player29 3647", "P28 Player25 3547", "P29 Driver 79590" },
            Describe(ShownAt(1)));
        Assert.Equal(new[] { "P25 Player25 16292", "P26 Player26 16252", "P27 Player28 15835", "P28 Player29 15763", "P29 Driver 255963" },
            Describe(ShownAt(4)));
    }

    [Fact]
    public void The_state_words_the_line_for_everyone_and_says_when_the_place_is_a_bound()
    {
        DriveRecording();

        var before = JObject.Parse(ShownAt(0).ToJson())["positionLine"]!;
        Assert.Equal(27, (int)before["position"]!);
        Assert.Equal(2369, (int)before["outOf"]!);
        Assert.Equal("everyone", (string?)before["among"]);
        Assert.Null(before["bound"]);

        var finish = JObject.Parse(ShownAt(4).ToJson())["positionLine"]!;
        Assert.Equal(36, (int)finish["position"]!);
        Assert.Equal("or-worse", (string?)finish["bound"]);
    }

    [Fact]
    public void The_setting_picks_the_board_and_the_status_line_says_which()
    {
        DriveRecording();

        Assert.Equal(new[] { Paths.EveryoneBoard(Route, Wrc2), Paths.RouteNames }, _transport.Sent.Select(r => r.Path));
        AssertRoute("Bergsøytjønn", wet: false, everyone: true);
        Assert.Equal(new[] { "Player25", "Player26", "Player28", "Player29" }, _tower.Status.Rivals);
    }

    [Fact]
    public void An_empty_board_gives_its_own_reason()
    {
        _transport.Script(Paths.EveryoneBoard(Route, Wrc2), () => new RaceNetResponse(204, ""));

        DriveRecording();

        Assert.All(_states, s => Assert.Equal(OverlayPhase.Hidden, s.Phase));
        Assert.Equal(TowerStatusKind.NoTimeTrialTimes, _tower.Status.Kind);
        AssertRoute("Bergsøytjønn", wet: false, everyone: true);
    }

    [Fact]
    public void The_friends_line_still_leaves_among_and_bound_out()
    {
        _settings.TimeTrialBoard = TimeTrialBoard.Friends;

        DriveRecording();

        var line = JObject.Parse(ShownAt(4).ToJson())["positionLine"]!;
        Assert.Null(line["among"]);
        Assert.Null(line["bound"]);
        AssertRoute("Bergsøytjønn", wet: false, everyone: false);
    }

    [Fact]
    public void Plugin_settings_carry_the_board_to_the_tower()
    {
        Assert.Equal(TimeTrialBoard.Friends, new PluginSettings().ToTowerSettings().TimeTrialBoard);
        Assert.Equal(TimeTrialBoard.Everyone,
            new PluginSettings { TimeTrialBoard = TimeTrialBoard.Everyone }.Normalized().ToTowerSettings().TimeTrialBoard);
    }
}
