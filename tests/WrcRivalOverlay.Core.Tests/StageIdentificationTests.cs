using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Stages;

namespace WrcRivalOverlay.Core.Tests;

public class StageIdentificationTests
{
    private readonly FakeClock _clock = new();
    private readonly FakeTokens _tokens = new();
    private readonly FakeTransport _transport;
    private readonly StageIdentifier _identifier;

    public StageIdentificationTests()
    {
        _transport = new FakeTransport(_clock);
        _identifier = new StageIdentifier(new RaceNetClient(_transport, _tokens, _clock));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task Each_Scandia_stage_is_found_from_its_route_when_it_starts(int stage)
    {
        LiveScandia.Before(_transport, stage);

        var result = await _identifier.IdentifyAsync(LiveScandia.Routes[stage - 1], LiveScandia.VehicleClass, pinnedClubId: null);

        var match = result.Match!;
        Assert.Equal(NoMatchReason.None, result.Reason);
        Assert.Equal("10002", match.ClubId);
        Assert.Equal("Club 02", match.ClubName);
        Assert.Equal(LiveScandia.RallyId, match.Rally.RallyId);
        Assert.Equal(stage, match.StageNumber);
        Assert.Equal(LiveScandia.Leaderboards[stage - 1], match.Stage.LeaderboardId);
        Assert.Equal(stage == 1 ? null : LiveScandia.Leaderboards[stage - 2], match.PreviousStage?.LeaderboardId);
        Assert.Equal($"SS{stage} {LiveScandia.RouteNames[stage - 1]}", match.Label);
    }

    // Rule 1: the Driver's clubs whose championship is active now, or only the pinned club.

    [Fact]
    public async Task Only_clubs_with_a_championship_active_now_are_searched()
    {
        LiveScandia.Before(_transport, 1);

        await _identifier.IdentifyAsync(89, 21, pinnedClubId: null);

        var clubsAsked = _transport.Sent.Select(r => r.Path).Where(p => p.EndsWith("?includeChampionship=true", StringComparison.Ordinal) && !p.Contains("memberships"));
        Assert.Equal(new[] { Paths.ClubOf("10001"), Paths.ClubOf("10002"), Paths.ClubOf("10003") }, clubsAsked);
    }

    [Fact]
    public async Task A_pinned_club_is_the_only_club_searched()
    {
        LiveScandia.Before(_transport, 1);

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: "10002");

        Assert.Equal(1, result.Match!.StageNumber);
        Assert.Equal(0, _transport.CountTo(Paths.ClubOf("10001")));
        Assert.Equal(0, _transport.CountTo(Paths.ClubOf("10003")));
    }

    [Fact]
    public async Task A_pinned_club_without_an_active_championship_gives_no_match()
    {
        LiveScandia.Before(_transport, 1);

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: "10004");

        Assert.Equal(NoMatchReason.NoOpenStageOnRoute, result.Reason);
        Assert.Equal(0, _transport.CountTo(Paths.ClubOf("10004")));
    }

    // Rule 2: rallies with status open.

    [Fact]
    public async Task A_closed_rally_is_not_matched()
    {
        LiveScandia.Before(_transport, 1, scandia => scandia["status"] = 2);

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: null);

        Assert.False(result.IsMatch);
        Assert.Equal(NoMatchReason.NoOpenStageOnRoute, result.Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public async Task An_upcoming_or_unknown_status_rally_is_not_matched(int status)
    {
        LiveScandia.Before(_transport, 1, scandia => scandia["status"] = status);

        Assert.Equal(NoMatchReason.NoOpenStageOnRoute, (await _identifier.IdentifyAsync(89, 21, null)).Reason);
    }

    // Rule 3: the first stage in order on this route that the Driver has no result on, in the right car class.

    [Fact]
    public async Task A_stage_the_Driver_already_has_a_result_on_is_not_matched()
    {
        LiveScandia.Before(_transport, 3);

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: null);

        Assert.Equal(NoMatchReason.NoOpenStageOnRoute, result.Reason);
    }

    [Fact]
    public async Task On_a_route_used_twice_the_first_undriven_stage_is_matched()
    {
        LiveScandia.Before(_transport, 4, scandia => scandia["stages"]![3]!["stageSettings"]!["routeID"] = 89);

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: null);

        Assert.Equal(4, result.Match!.StageNumber);
    }

    [Fact]
    public async Task On_a_route_used_twice_the_earlier_stage_wins_while_both_are_undriven()
    {
        LiveScandia.Before(_transport, 1, scandia => scandia["stages"]![3]!["stageSettings"]!["routeID"] = 89);

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: null);

        Assert.Equal(1, result.Match!.StageNumber);
    }

    [Fact]
    public async Task A_rally_for_another_car_class_is_not_matched()
    {
        LiveScandia.Before(_transport, 1);

        var result = await _identifier.IdentifyAsync(89, 22, pinnedClubId: null);

        Assert.Equal(NoMatchReason.NoOpenStageOnRoute, result.Reason);
    }

    [Fact]
    public async Task A_rally_that_fixes_no_car_class_matches_any_class()
    {
        LiveScandia.Before(_transport, 1, scandia => ((JObject)scandia["eventSettings"]!).Remove("vehicleClassID"));

        var result = await _identifier.IdentifyAsync(89, 22, pinnedClubId: null);

        Assert.Equal(1, result.Match!.StageNumber);
    }

    [Fact]
    public async Task A_route_no_open_rally_uses_gives_no_match()
    {
        LiveScandia.Before(_transport, 1);

        var result = await _identifier.IdentifyAsync(4242, 21, pinnedClubId: null);

        Assert.Equal(NoMatchReason.NoOpenStageOnRoute, result.Reason);
    }

    // Rule 4: a stage seen finished in this run of SimHub counts as driven.

    [Fact]
    public async Task A_stage_finished_in_this_run_counts_as_driven_before_RaceNet_lists_it()
    {
        LiveScandia.Before(_transport, 2);
        _identifier.RecordFinished(LiveScandia.Leaderboards[1]);

        var result = await _identifier.IdentifyAsync(95, 21, pinnedClubId: null);

        Assert.Equal(NoMatchReason.NoOpenStageOnRoute, result.Reason);
    }

    [Fact]
    public async Task A_restart_after_finishing_moves_on_to_the_next_stage_on_the_same_route()
    {
        LiveScandia.Before(_transport, 2, scandia => scandia["stages"]![3]!["stageSettings"]!["routeID"] = 95);
        _identifier.RecordFinished(LiveScandia.Leaderboards[1]);

        var result = await _identifier.IdentifyAsync(95, 21, pinnedClubId: null);

        Assert.Equal(4, result.Match!.StageNumber);
        Assert.Equal(0, _transport.CountTo(Paths.Board(LiveScandia.Leaderboards[1], false)));
    }

    // Rule 5: one candidate is the match; with several, the club matched on the previous stage, else no match.

    [Fact]
    public async Task Candidates_in_two_clubs_are_ambiguous()
    {
        LiveScandia.Before(_transport, 1);
        AddRallyOnRoute89InClub124();

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: null);

        Assert.False(result.IsMatch);
        Assert.Equal(NoMatchReason.Ambiguous, result.Reason);
    }

    [Fact]
    public async Task Among_several_candidates_the_club_matched_on_the_previous_stage_wins()
    {
        LiveScandia.Before(_transport, 1);
        AddRallyOnRoute89InClub124();
        var previous = await _identifier.IdentifyAsync(95, 21, pinnedClubId: null); // SS2's route, only in 10002.

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: null);

        Assert.Equal("10002", previous.Match!.ClubId);
        Assert.Equal("10002", result.Match!.ClubId);
        Assert.Equal(1, result.Match.StageNumber);
    }

    [Fact]
    public async Task Pinning_a_club_settles_candidates_in_two_clubs()
    {
        LiveScandia.Before(_transport, 1);
        AddRallyOnRoute89InClub124();

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: "10003");

        Assert.Equal("10003", result.Match!.ClubId);
        Assert.Equal("Other rally", result.Match.Rally.Location);
    }

    [Fact]
    public async Task Two_candidates_in_the_previous_club_stay_ambiguous()
    {
        LiveScandia.Before(_transport, 1);
        var club = JObject.Parse(_transport.Bodies[Paths.Club]);
        var estonia = club["currentChampionship"]!["events"]!.Single(e => (string?)e["eventSettings"]!["location"] == "Rally Estonia");
        estonia["stages"]![0]!["stageSettings"]!["routeID"] = 89;
        _transport.Bodies[Paths.Club] = club.ToString();
        _transport.Bodies[Paths.Board((string)estonia["stages"]![0]!["leaderboardID"]!, false)] = EmptyBoard;
        await _identifier.IdentifyAsync(95, 21, pinnedClubId: null);

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: null);

        Assert.Equal(NoMatchReason.Ambiguous, result.Reason);
    }

    // No match: the reasons the status line shows.

    [Fact]
    public async Task Without_a_sign_in_the_reason_is_sign_in_needed()
    {
        LiveScandia.Before(_transport, 1);
        _tokens.Current = null;

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: null);

        Assert.Equal(NoMatchReason.SignInNeeded, result.Reason);
    }

    [Fact]
    public async Task When_the_club_list_fails_the_reason_is_the_RaceNet_error()
    {
        LiveScandia.Before(_transport, 1);
        _transport.Script(Paths.Memberships, () => new RaceNetResponse(500, ""));

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: null);

        Assert.Equal(NoMatchReason.RaceNetError, result.Reason);
        Assert.Equal("RaceNet answered 500", result.Error);
    }

    [Fact]
    public async Task A_club_that_fails_to_load_does_not_stop_a_match_in_another()
    {
        LiveScandia.Before(_transport, 1);
        _transport.Bodies.Remove(Paths.ClubOf("10001")); // Answers 404.

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: null);

        Assert.Equal("10002", result.Match!.ClubId);
        Assert.Equal("RaceNet answered 404", result.Error);
    }

    [Fact]
    public async Task With_no_candidate_after_a_failure_the_reason_is_the_RaceNet_error()
    {
        LiveScandia.Before(_transport, 1);
        _transport.Script(Paths.Board(LiveScandia.Leaderboards[0], false), () => new RaceNetResponse(503, ""));

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: null);

        Assert.Equal(NoMatchReason.RaceNetError, result.Reason);
        Assert.Equal("RaceNet answered 503", result.Error);
    }

    [Fact]
    public async Task A_sign_in_failure_part_way_gives_sign_in_needed()
    {
        LiveScandia.Before(_transport, 1);
        _transport.Script(Paths.Board(LiveScandia.Leaderboards[0], false), () => new RaceNetResponse(401, ""));

        var result = await _identifier.IdentifyAsync(89, 21, pinnedClubId: null);

        Assert.Equal(NoMatchReason.SignInNeeded, result.Reason);
    }

    private const string EmptyBoard = """{ "entries": [], "isPlayerInLeaderboard": false, "next": null }""";

    private void AddRallyOnRoute89InClub124()
    {
        _transport.Bodies[Paths.ClubOf("10003")] = """
            { "clubID": "10003", "clubName": "Club 03", "currentChampionship": { "events": [
                { "id": "other", "status": 1, "eventSettings": { "vehicleClassID": 21, "location": "Other rally" },
                  "stages": [ { "leaderboardID": "otherSS1", "stageSettings": { "routeID": 89, "route": "Tovsli" } } ] } ] } }
            """;
        _transport.Bodies[Paths.Board("otherSS1", false, clubId: "10003")] = EmptyBoard;
    }
}
