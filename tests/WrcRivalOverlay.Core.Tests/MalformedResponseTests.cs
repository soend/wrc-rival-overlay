using WrcRivalOverlay.Core.RaceNet;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>RaceNet's API is unofficial. Whatever comes back, the client returns a result and never throws.</summary>
public class MalformedResponseTests
{
    private readonly FakeClock _clock = new();
    private readonly FakeTransport _transport;
    private readonly RaceNetClient _client;

    public MalformedResponseTests()
    {
        _transport = new FakeTransport(_clock);
        _client = new RaceNetClient(_transport, new FakeTokens(), _clock);
    }

    public static TheoryData<string, string?> Unreadable()
    {
        var data = new TheoryData<string, string?>();
        var cases = new (string Name, string Fixture)[]
        {
            ("clubs", "memberships.json"), ("club", "club-10002.json"), ("board", "ss2-board-stage.json"), ("splits", "ss1-splits-player02.json"),
        };
        foreach (var (name, fixture) in cases)
        {
            var full = Fixtures.Read(fixture);
            data.Add(name, full.Substring(0, full.Length / 2)); // Truncated mid-response.
            data.Add(name, null);
            data.Add(name, "");
            data.Add(name, "null");
            data.Add(name, "[]");
            data.Add(name, "\"text\"");
            data.Add(name, "<html><body>Service Unavailable</body></html>");
            data.Add(name, "{ \"a\": " + new string('[', 100_000) + new string(']', 100_000) + " }");
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Unreadable))]
    public async Task Body_that_is_not_a_json_object_is_a_malformed_failure(string call, string? body)
    {
        var result = await Call(call, () => new RaceNetResponse(200, body));

        Assert.Equal(RaceNetFailure.Malformed, result);
    }

    [Theory]
    [InlineData("clubs", "{}")]
    [InlineData("clubs", """{ "activeMemberships": "none" }""")]
    [InlineData("board", "{}")]
    [InlineData("board", """{ "entries": null, "isPlayerInLeaderboard": true }""")]
    [InlineData("board", """{ "entries": { "0": {} } }""")]
    public async Task Response_missing_its_main_list_is_a_malformed_failure(string call, string body)
    {
        Assert.Equal(RaceNetFailure.Malformed, await Call(call, () => new RaceNetResponse(200, body)));
    }

    [Fact]
    public async Task Memberships_with_missing_or_wrong_typed_fields_keep_what_can_be_read()
    {
        _transport.Bodies[Paths.Memberships] = """
            { "activeMemberships": [ 1, null, { "clubID": null }, { "clubName": "No id" },
                { "clubID": 7, "clubName": 5, "currentChampionshipSummary": "yes" },
                { "clubID": "8", "clubName": "Eight", "currentChampionshipSummary": { "isActiveNow": "true" } } ] }
            """;

        var clubs = (await _client.GetClubsAsync()).Value!;

        Assert.Equal(new[] { "7", "8" }, clubs.Select(c => c.ClubId));
        Assert.Equal("", clubs[0].ClubName);
        Assert.All(clubs, c => Assert.False(c.IsActiveNow));
    }

    [Fact]
    public async Task Club_without_a_current_championship_has_no_rallies()
    {
        _transport.Bodies[Paths.Club] = """{ "clubID": "10002", "clubName": "Club 02", "currentChampionship": null }""";

        var club = await _client.GetClubAsync("10002");

        Assert.True(club.IsSuccess);
        Assert.Empty(club.Value!.Rallies);
    }

    [Fact]
    public async Task Club_rallies_and_stages_with_missing_or_wrong_typed_fields_keep_what_can_be_read()
    {
        _transport.Bodies[Paths.Club] = """
            { "currentChampionship": { "events": [ 1, { "id": "no-status" }, { "id": "text-status", "status": "1" },
                { "id": "odd", "status": 99, "stages": "none" },
                { "id": "c", "status": 1, "eventSettings": "x",
                  "stages": [ null, { "leaderboardID": 5, "stageSettings": { "routeID": "89" } },
                              { "leaderboardID": "lb3", "stageSettings": { "routeID": 89, "route": "Tovsli" } } ] } ] } }
            """;

        var club = (await _client.GetClubAsync("10002")).Value!;

        Assert.Equal("10002", club.ClubId);
        Assert.Equal(new[] { "odd", "c" }, club.Rallies.Select(r => r.RallyId));
        Assert.Equal(RallyStatus.Unknown, club.Rallies[0].Status);
        Assert.Empty(club.Rallies[0].Stages);

        var rally = club.Rallies[1];
        Assert.Equal(RallyStatus.Open, rally.Status);
        Assert.Null(rally.VehicleClassId);
        Assert.Equal(3, rally.Stages.Count);
        Assert.Null(rally.Stages[0].LeaderboardId);
        Assert.Null(rally.Stages[0].RouteId);
        Assert.Equal("5", rally.Stages[1].LeaderboardId);
        Assert.Null(rally.Stages[1].RouteId);
        Assert.Equal(89, rally.Stages[2].RouteId);
    }

    [Fact]
    public async Task Board_entries_with_wrong_typed_fields_keep_what_can_be_read()
    {
        _transport.Bodies[Paths.Board("lb1", false)] = """
            { "entries": [ { "displayName": 1, "time": 5 }, "junk",
                { "displayName": "A", "wrcPlayerId": 2, "rank": "1", "time": "00:05:00.0000000",
                  "timeAccumulated": "00:05:00.0000000", "timePenalty": 10, "playerEntry": "true" } ],
              "isPlayerInLeaderboard": "yes", "next": 5 }
            """;

        var board = await _client.GetBoardAsync("10002", "lb1", cumulative: false);

        var entry = Assert.Single(board.Value!.Entries);
        Assert.Equal("A", entry.DisplayName);
        Assert.Null(entry.WrcPlayerId);
        Assert.Equal(0, entry.Rank);
        Assert.Equal(0, entry.TimePenaltyMs);
        Assert.False(entry.IsPlayerEntry);
        Assert.False(board.Value.IsPlayerInLeaderboard);
        Assert.Single(_transport.Sent);
    }

    [Theory]
    [InlineData(5, 1_500_000)]
    [InlineData(6, 960_000)]
    public async Task Penalty_only_entry_with_null_ids_parses_without_failing(int stage, long penaltyMs)
    {
        var leaderboardId = LiveScandia.Leaderboards[stage - 1];

        foreach (var cumulative in new[] { false, true })
        {
            var board = await _client.GetBoardAsync("10002", leaderboardId, cumulative);

            var rival18 = Assert.Single(board.Value!.Entries, e => e.DisplayName == "Rival18");
            Assert.Null(rival18.WrcPlayerId);
            Assert.Null(rival18.LeaderboardId);
            Assert.Equal(penaltyMs, rival18.TimeMs);
            Assert.Equal(penaltyMs, rival18.TimePenaltyMs);
        }
    }

    [Theory]
    [InlineData("""{ "data": "x" }""")]
    [InlineData("""{ "data": { "player": { "performanceAnalysisMetadata": "x" } } }""")]
    [InlineData("""{ "data": { "player": { "performanceAnalysisMetadata": { "sectorTimes": [56676, 61002] } } } }""")]
    [InlineData("""{ "data": { "player": { "performanceAnalysisMetadata": { "sectorTimes": "00:56:676" } } } }""")]
    [InlineData("""{ "data": { "player": { "performanceAnalysisMetadata": { "sectorTimes": ["00:56:676", null] } } } }""")]
    public async Task Ghost_with_wrong_typed_split_times_is_a_result_without_splits(string body)
    {
        _transport.Bodies[Paths.Splits("lb1", "p1")] = body;

        var result = await _client.GetSplitsAsync("lb1", "p1");

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
    }

    private async Task<RaceNetFailure> Call(string call, Func<RaceNetResponse> answer)
    {
        switch (call)
        {
            case "clubs":
                _transport.Script(Paths.Memberships, answer);
                return (await _client.GetClubsAsync()).Failure;
            case "club":
                _transport.Script(Paths.Club, answer);
                return (await _client.GetClubAsync("10002")).Failure;
            case "board":
                _transport.Script(Paths.Board("lb1", false), answer);
                return (await _client.GetBoardAsync("10002", "lb1", cumulative: false)).Failure;
            default:
                _transport.Script(Paths.Splits("lb1", "p1"), answer);
                return (await _client.GetSplitsAsync("lb1", "p1")).Failure;
        }
    }
}
