using System.Globalization;
using WrcRivalOverlay.Core.RaceNet;

namespace WrcRivalOverlay.Core.Tests;

public sealed class RaceNetClientTests : IDisposable
{
    private readonly FakeClock _clock = new();
    private readonly FakeTokens _tokens = new();
    private readonly FakeTransport _transport;
    private readonly RaceNetClient _client;

    // Stands in for a stage run's retryUntil token: cancelled at the finish.
    private readonly CancellationTokenSource _stage = new();

    public RaceNetClientTests()
    {
        _transport = new FakeTransport(_clock);
        _client = new RaceNetClient(_transport, _tokens, _clock);
    }

    public void Dispose() => _stage.Dispose();

    [Fact]
    public async Task Active_clubs_come_from_the_memberships_call_with_the_access_token()
    {
        var result = await _client.GetClubsAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal(12, result.Value!.Count);
        var club = result.Value.Single(c => c.ClubId == "10002");
        Assert.Equal("Club 02", club.ClubName);
        Assert.True(club.IsActiveNow);
        Assert.False(result.Value.Single(c => c.ClubId == "10004").IsActiveNow);
        Assert.Equal(new[] { "10001", "10002", "10003" }, result.Value.Where(c => c.IsActiveNow).Select(c => c.ClubId));

        var sent = Assert.Single(_transport.Sent);
        Assert.Equal(Paths.Memberships, sent.Path);
        Assert.Equal("token-1", sent.Token);
    }

    [Fact]
    public async Task Club_lists_its_rallies_with_status_class_and_ordered_stages()
    {
        var result = await _client.GetClubAsync("10002");

        Assert.True(result.IsSuccess);
        var club = result.Value!;
        Assert.Equal("10002", club.ClubId);
        Assert.Equal("Club 02", club.ClubName);
        Assert.Equal(9, club.Rallies.Count);

        var scandia = club.Rallies.Single(r => r.RallyId == "eventScandia");
        Assert.Equal("Rally Scandia", scandia.Location);
        Assert.Equal(RallyStatus.Closed, scandia.Status);
        Assert.Equal(21, scandia.VehicleClassId);
        Assert.Equal(new int?[] { 89, 95, 88, 96, 87, 98 }, scandia.Stages.Select(s => s.RouteId));
        Assert.Equal("scandiaSS1", scandia.Stages[0].LeaderboardId);
        Assert.Equal("Tovsli", scandia.Stages[0].RouteName);
        Assert.Equal("scandiaSS6", scandia.Stages[5].LeaderboardId);

        Assert.Equal(RallyStatus.Open, club.Rallies.Single(r => r.Location == "Rally Estonia").Status);
        Assert.Equal(RallyStatus.Upcoming, club.Rallies.Single(r => r.Location == "FORUM8 Rally Japan").Status);
        Assert.Equal(Paths.Club, Assert.Single(_transport.Sent).Path);
    }

    [Fact]
    public async Task Stage_board_and_overall_standings_come_from_the_leaderboard_call()
    {
        var stage = await _client.GetBoardAsync("10002", "scandiaSS2", cumulative: false);
        var overall = await _client.GetBoardAsync("10002", "scandiaSS2", cumulative: true);

        Assert.Equal(18, stage.Value!.Entries.Count);
        Assert.Equal(18, overall.Value!.Entries.Count);
        Assert.Equal("Rival12", overall.Value.Entries[0].DisplayName);
        Assert.Equal(818_496, overall.Value.Entries[0].TimeAccumulatedMs);
        Assert.True(stage.Value.IsPlayerInLeaderboard);
        Assert.Equal(new[] { Paths.Board("scandiaSS2", false), Paths.Board("scandiaSS2", true) },
            _transport.Sent.Select(r => r.Path));
    }

    [Fact]
    public async Task Board_follows_the_next_cursor_and_joins_the_pages()
    {
        var first = Paths.Board("lb1", false);
        _transport.Bodies[first] = Page("A", next: "page 2");
        _transport.Bodies[first + "&Cursor=page%202"] = Page("B", next: "p3");
        _transport.Bodies[first + "&Cursor=p3"] = Page("C", next: null);

        var board = await _client.GetBoardAsync("10002", "lb1", cumulative: false);

        Assert.Equal(new[] { "A", "B", "C" }, board.Value!.Entries.Select(e => e.DisplayName));
        Assert.Null(board.Value.Next);
        Assert.Equal(3, _transport.Sent.Count);
    }

    [Fact]
    public async Task Board_stops_paging_when_the_cursor_repeats()
    {
        var first = Paths.Board("lb1", false);
        _transport.Bodies[first] = Page("A", next: "again");
        _transport.Bodies[first + "&Cursor=again"] = Page("B", next: "again");

        var board = await _client.GetBoardAsync("10002", "lb1", cumulative: false);

        Assert.Equal(new[] { "A", "B" }, board.Value!.Entries.Select(e => e.DisplayName));
        Assert.Equal(2, _transport.Sent.Count);
    }

    [Fact]
    public async Task Splits_come_from_the_ghost_call_as_durations()
    {
        var result = await _client.GetSplitsAsync("scandiaSS1", "player02");

        Assert.Equal(new long[] { 92_521, 75_205, 55_320, 50_232, 55_280, 64_793, 56_675, 90_760 }, result.Value);
        Assert.Equal(Paths.Splits("scandiaSS1", "player02"), Assert.Single(_transport.Sent).Path);
    }

    [Fact]
    public async Task Splits_fetched_once_are_held_in_memory_without_a_cache_on_disk()
    {
        Assert.Null(_client.SplitsHeld("scandiaSS1", "player02"));

        var fetched = await _client.GetSplitsAsync("scandiaSS1", "player02");
        var again = await _client.GetSplitsAsync("scandiaSS1", "player02");

        Assert.Equal(fetched.Value, _client.SplitsHeld("scandiaSS1", "player02"));
        Assert.Equal(fetched.Value, again.Value);
        Assert.Single(_transport.Sent);
    }

    [Fact]
    public async Task A_result_without_splits_is_not_held_so_it_is_asked_for_again()
    {
        _transport.Bodies[Paths.Splits("lb1", "p1")] = """{ "data": { "player": null, "rival": null } }""";

        await _client.GetSplitsAsync("lb1", "p1");
        await _client.GetSplitsAsync("lb1", "p1");

        Assert.Null(_client.SplitsHeld("lb1", "p1"));
        Assert.Equal(2, _transport.Sent.Count);
    }

    [Fact]
    public async Task Ghost_without_split_times_is_a_result_without_splits_not_a_failure()
    {
        _transport.Bodies[Paths.Splits("lb1", "p1")] = """{ "data": { "player": null, "rival": null } }""";

        var result = await _client.GetSplitsAsync("lb1", "p1");

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task Error_status_is_a_failed_request_even_with_a_readable_body(int status)
    {
        _transport.Script(Paths.Club, () => new RaceNetResponse(status, "{}"));

        var result = await _client.GetClubAsync("10002");

        Assert.False(result.IsSuccess);
        Assert.Equal(RaceNetFailure.Request, result.Failure);
        Assert.Contains(status.ToString(CultureInfo.InvariantCulture), result.Error);
    }

    [Fact]
    public async Task Transport_exception_is_a_failed_request()
    {
        _transport.Script(Paths.Club, () => throw new HttpRequestException("No route to host"));

        var result = await _client.GetClubAsync("10002");

        Assert.Equal(RaceNetFailure.Request, result.Failure);
        Assert.Contains("No route to host", result.Error);
    }

    [Fact]
    public async Task Invalid_token_is_renewed_once_and_the_request_retried_with_the_new_token()
    {
        _tokens.Renewals.Enqueue("token-2");
        _transport.Script(Paths.Club, () => new RaceNetResponse(401, ""));

        var result = await _client.GetClubAsync("10002");

        Assert.True(result.IsSuccess);
        Assert.Equal(1, _tokens.RenewCount);
        Assert.Equal(new[] { "token-1", "token-2" }, _transport.Sent.Select(r => r.Token));
    }

    [Fact]
    public async Task Token_refused_again_after_renewal_is_a_sign_in_failure_without_further_retries()
    {
        _tokens.Renewals.Enqueue("token-2");
        _tokens.Renewals.Enqueue("token-3");
        _transport.Script(Paths.Club, () => new RaceNetResponse(401, ""), () => new RaceNetResponse(401, ""));
        // Even while a stage is under way, a sign-in failure is not retried.
        var result = await _client.GetClubAsync("10002", retryUntil: _stage.Token);

        Assert.Equal(RaceNetFailure.SignIn, result.Failure);
        Assert.Equal(1, _tokens.RenewCount);
        Assert.Equal(2, _transport.Sent.Count);
    }

    [Fact]
    public async Task Failed_renewal_is_a_sign_in_failure()
    {
        _transport.Script(Paths.Club, () => new RaceNetResponse(401, ""));

        var result = await _client.GetClubAsync("10002");

        Assert.Equal(RaceNetFailure.SignIn, result.Failure);
        Assert.Single(_transport.Sent);
    }

    [Fact]
    public async Task Without_a_token_nothing_is_sent_and_the_failure_is_sign_in()
    {
        _tokens.Current = null;

        var result = await _client.GetClubsAsync();

        Assert.Equal(RaceNetFailure.SignIn, result.Failure);
        Assert.Empty(_transport.Sent);
    }

    [Fact]
    public async Task Failed_request_is_not_retried_when_the_caller_gives_no_retry_token()
    {
        _transport.Script(Paths.Club, () => new RaceNetResponse(500, ""));

        var result = await _client.GetClubAsync("10002");

        Assert.Equal(RaceNetFailure.Request, result.Failure);
        Assert.Single(_transport.Sent);
    }

    [Fact]
    public async Task During_a_stage_a_failed_request_is_retried_with_waits_growing_from_2_to_30_seconds()
    {
        _transport.Script(Paths.Club,
            () => new RaceNetResponse(500, ""),
            () => throw new HttpRequestException("timeout"),
            () => new RaceNetResponse(200, "not json"),
            () => new RaceNetResponse(502, ""),
            () => new RaceNetResponse(503, ""),
            () => new RaceNetResponse(500, ""));
        var start = _clock.UtcNow;

        var result = await _client.GetClubAsync("10002", retryUntil: _stage.Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(new double[] { 0, 2, 6, 14, 30, 60, 90 }, _transport.Sent.Select(r => (r.At - start).TotalSeconds));
    }

    [Fact]
    public async Task Retrying_stops_at_the_finish()
    {
        _transport.Script(Paths.Club, Enumerable.Repeat<Func<RaceNetResponse>>(() => new RaceNetResponse(500, ""), 10).ToArray());
        _transport.OnRequest = _ =>
        {
            if (_transport.Sent.Count == 3)
                _stage.Cancel();
            return Task.CompletedTask;
        };

        var result = await _client.GetClubAsync("10002", retryUntil: _stage.Token);

        Assert.Equal(RaceNetFailure.Request, result.Failure);
        Assert.Equal(3, _transport.Sent.Count);
    }

    [Fact]
    public async Task The_finish_ends_a_wait_before_the_next_retry()
    {
        _transport.Script(Paths.Club, () => new RaceNetResponse(500, ""));
        _clock.HoldWaits = true;

        var call = _client.GetClubAsync("10002", retryUntil: _stage.Token);
        Assert.False(call.IsCompleted);
        _stage.Cancel();
        var result = await call.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(RaceNetFailure.Request, result.Failure);
        Assert.Single(_transport.Sent);
    }

    [Fact]
    public async Task A_call_from_the_settings_screen_during_a_stage_tries_once()
    {
        _transport.Script(Paths.Club, () => new RaceNetResponse(500, ""));
        _transport.Script(Paths.Memberships, () => new RaceNetResponse(500, ""));
        _clock.HoldWaits = true;
        var stageCall = _client.GetClubAsync("10002", retryUntil: _stage.Token);
        Assert.False(stageCall.IsCompleted);
        _clock.Advance(TimeSpan.FromSeconds(1));

        var clubs = await _client.GetClubsAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(RaceNetFailure.Request, clubs.Failure);
        Assert.Equal(1, _transport.CountTo(Paths.Memberships));
        _stage.Cancel();
        await stageCall.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Requests_start_at_least_half_a_second_apart()
    {
        var start = _clock.UtcNow;

        await _client.GetClubsAsync();
        await _client.GetClubAsync("10002");
        await _client.GetBoardAsync("10002", "scandiaSS2", cumulative: false);
        await _client.GetSplitsAsync("scandiaSS1", "player02");

        Assert.Equal(new[] { 0, 0.5, 1.0, 1.5 }, _transport.Sent.Select(r => (r.At - start).TotalSeconds));
    }

    [Fact]
    public async Task A_request_that_took_longer_than_the_spacing_lets_the_next_go_at_once()
    {
        var start = _clock.UtcNow;
        _transport.OnRequest = _ =>
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            return Task.CompletedTask;
        };

        await _client.GetClubsAsync();
        await _client.GetClubAsync("10002");

        Assert.Equal(new double[] { 0, 1 }, _transport.Sent.Select(r => (r.At - start).TotalSeconds));
    }

    [Fact]
    public async Task Only_one_request_is_in_flight_at_a_time()
    {
        var release = new TaskCompletionSource();
        var inFlight = 0;
        var mostInFlight = 0;
        _transport.OnRequest = async _ =>
        {
            mostInFlight = Math.Max(mostInFlight, ++inFlight);
            await release.Task;
            inFlight--;
        };

        var first = _client.GetClubsAsync();
        var second = _client.GetClubAsync("10002");
        Assert.Single(_transport.Sent);
        release.SetResult();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, _transport.Sent.Count);
        Assert.Equal(1, mostInFlight);
    }

    [Fact]
    public async Task Slow_down_answer_holds_the_next_request_for_as_long_as_RaceNet_asked()
    {
        _transport.Script(Paths.Memberships, () => new RaceNetResponse(429, "", TimeSpan.FromSeconds(7)));
        var start = _clock.UtcNow;

        var slowed = await _client.GetClubsAsync();
        await _client.GetClubAsync("10002");

        Assert.Equal(RaceNetFailure.Request, slowed.Failure);
        Assert.Equal(new double[] { 0, 7 }, _transport.Sent.Select(r => (r.At - start).TotalSeconds));
    }

    [Fact]
    public async Task During_a_stage_a_slow_down_retry_waits_the_time_asked_instead_of_the_usual_2_seconds()
    {
        _transport.Script(Paths.Club, () => new RaceNetResponse(429, "", TimeSpan.FromSeconds(12)));
        var start = _clock.UtcNow;

        var result = await _client.GetClubAsync("10002", retryUntil: _stage.Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(new double[] { 0, 12 }, _transport.Sent.Select(r => (r.At - start).TotalSeconds));
    }

    [Fact]
    public async Task Club_and_rally_lists_are_held_in_memory_for_ten_minutes()
    {
        await _client.GetClubsAsync();
        await _client.GetClubAsync("10002");
        _clock.Advance(TimeSpan.FromMinutes(9.9));
        var clubs = await _client.GetClubsAsync();
        var club = await _client.GetClubAsync("10002");

        Assert.Equal(12, clubs.Value!.Count);
        Assert.Equal(9, club.Value!.Rallies.Count);
        Assert.Equal(1, _transport.CountTo(Paths.Memberships));
        Assert.Equal(1, _transport.CountTo(Paths.Club));

        _clock.Advance(TimeSpan.FromMinutes(0.1));
        await _client.GetClubsAsync();
        await _client.GetClubAsync("10002");

        Assert.Equal(2, _transport.CountTo(Paths.Memberships));
        Assert.Equal(2, _transport.CountTo(Paths.Club));
    }

    [Fact]
    public async Task A_failed_list_is_not_held()
    {
        _transport.Script(Paths.Club, () => new RaceNetResponse(500, ""));

        await _client.GetClubAsync("10002");
        var second = await _client.GetClubAsync("10002");

        Assert.True(second.IsSuccess);
        Assert.Equal(2, _transport.CountTo(Paths.Club));
    }

    [Fact]
    public async Task Boards_are_fetched_fresh_every_time()
    {
        await _client.GetBoardAsync("10002", "scandiaSS2", cumulative: true);
        await _client.GetBoardAsync("10002", "scandiaSS2", cumulative: true);

        Assert.Equal(2, _transport.Sent.Count);
    }

    [Fact]
    public async Task Splits_held_on_disk_are_not_fetched_again_after_a_restart()
    {
        var folder = Path.Combine(Path.GetTempPath(), "splits-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = await new RaceNetClient(_transport, _tokens, _clock, new SplitsCache(folder))
                .GetSplitsAsync("scandiaSS1", "player02");
            var again = await new RaceNetClient(_transport, _tokens, _clock, new SplitsCache(folder))
                .GetSplitsAsync("scandiaSS1", "player02");

            Assert.Equal(first.Value, again.Value);
            Assert.Equal(540_786, again.Value!.Sum());
            Assert.Single(_transport.Sent);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_result_without_splits_is_asked_for_again_since_its_ghost_may_still_appear()
    {
        var folder = Path.Combine(Path.GetTempPath(), "splits-" + Guid.NewGuid().ToString("N"));
        try
        {
            var client = new RaceNetClient(_transport, _tokens, _clock, new SplitsCache(folder));
            _transport.Script(Paths.Splits("scandiaSS1", "player02"),
                () => new RaceNetResponse(200, """{ "data": { "player": null } }"""));

            var none = await client.GetSplitsAsync("scandiaSS1", "player02");
            var later = await client.GetSplitsAsync("scandiaSS1", "player02");

            Assert.Null(none.Value);
            Assert.Equal(8, later.Value!.Count);
            Assert.Equal(2, _transport.Sent.Count);
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Fetching_a_club_deletes_the_splits_kept_for_its_closed_rallies()
    {
        var folder = Path.Combine(Path.GetTempPath(), "splits-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new SplitsCache(folder);
            cache.Save("scandiaSS1", "player02", new long[] { 1 });
            cache.Save("someOpenStage", "player02", new long[] { 2 });

            var club = await new RaceNetClient(_transport, _tokens, _clock, cache).GetClubAsync("10002");

            Assert.Equal(RallyStatus.Closed, club.Value!.Rallies.Single(r => r.Stages.Any(s => s.LeaderboardId == "scandiaSS1")).Status);
            var afterRestart = new RaceNetClient(_transport, _tokens, _clock, new SplitsCache(folder));
            Assert.Null(afterRestart.SplitsHeld("scandiaSS1", "player02"));
            Assert.Equal(new long[] { 2 }, afterRestart.SplitsHeld("someOpenStage", "player02"));
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    internal static string Page(string name, string? next) =>
        $$"""
        { "entries": [ { "displayName": "{{name}}", "wrcPlayerId": "{{name}}-id", "rank": 1, "time": "00:05:00.0000000",
                         "timeAccumulated": "00:05:00.0000000", "playerEntry": false } ],
          "isPlayerInLeaderboard": false, "next": {{(next == null ? "null" : "\"" + next + "\"")}} }
        """;
}
