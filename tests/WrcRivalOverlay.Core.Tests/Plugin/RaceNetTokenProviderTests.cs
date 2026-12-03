using System.Net;
using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

public sealed class RaceNetTokenProviderTests : IDisposable
{
    private readonly FakeHttp _http = new();
    private readonly FakeClock _clock = new();
    private readonly RaceNetTokenProvider _tokens;

    public RaceNetTokenProviderTests()
    {
        _tokens = new RaceNetTokenProvider(new HttpClient(_http), _clock);
    }

    public void Dispose() => _http.Dispose();

    [Fact]
    public async Task Renews_the_way_the_RaceNet_site_does()
    {
        _tokens.SetRefreshToken("refresh-1");
        _http.Json(FakeHttp.Tokens("access-1"));

        Assert.Equal("access-1", (await _tokens.GetAsync(default)).AccessToken);

        var (request, body) = Assert.Single(_http.Sent);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://web-api.racenet.com/api/identity/refresh-auth", request.RequestUri!.ToString());
        Assert.Equal("RACENET-REFRESH-TOKEN=refresh-1", string.Join(";", request.Headers.GetValues("Cookie")));
        Assert.Equal("https://racenet.com", string.Join("", request.Headers.GetValues("Origin")));
        Assert.Equal("https://racenet.com/", string.Join("", request.Headers.GetValues("Referer")));
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
        Assert.Equal("""{"clientId":"RACENET_1_JS_WEB_APP","grantType":"refresh_token","redirectUri":"https://racenet.com/oauthCallback"}""", body);
    }

    [Fact]
    public async Task Keeps_the_access_token_until_five_minutes_before_it_runs_out()
    {
        _tokens.SetRefreshToken("refresh-1");
        _http.Json(FakeHttp.Tokens("access-1", expiresIn: 3600));
        _http.Json(FakeHttp.Tokens("access-2", expiresIn: 3600));

        await _tokens.GetAsync(default);
        _clock.Advance(TimeSpan.FromMinutes(54));
        Assert.Equal("access-1", (await _tokens.GetAsync(default)).AccessToken);
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("access-2", (await _tokens.GetAsync(default)).AccessToken);
        Assert.Equal(2, _http.Sent.Count);
    }

    [Fact]
    public async Task Without_a_lifetime_an_hour_is_assumed()
    {
        _tokens.SetRefreshToken("refresh-1");
        _http.Json(FakeHttp.Tokens("access-1", expiresIn: null));
        _http.Json(FakeHttp.Tokens("access-2"));

        await _tokens.GetAsync(default);
        _clock.Advance(TimeSpan.FromMinutes(54));
        Assert.Equal("access-1", (await _tokens.GetAsync(default)).AccessToken);
        _clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal("access-2", (await _tokens.GetAsync(default)).AccessToken);
    }

    [Fact]
    public async Task A_rotated_refresh_token_is_used_next_and_announced()
    {
        var rotated = new List<string>();
        _tokens.RefreshTokenRotated += rotated.Add;
        _tokens.SetRefreshToken("refresh-1");
        _http.Json(FakeHttp.Tokens("access-1", "refresh-2"));
        _http.Json(FakeHttp.Tokens("access-2", "refresh-2"));

        await _tokens.GetAsync(default);
        Assert.Equal("access-2", (await _tokens.RenewAsync(default)).AccessToken);

        Assert.Equal("RACENET-REFRESH-TOKEN=refresh-2", string.Join(";", _http.Sent[1].Request.Headers.GetValues("Cookie")));
        Assert.Equal(new[] { "refresh-2" }, rotated);
    }

    [Fact]
    public async Task A_refresh_token_sent_only_as_a_cookie_is_picked_up()
    {
        _tokens.SetRefreshToken("refresh-1");
        _http.Answers.Enqueue(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(FakeHttp.Tokens("access-1")) };
            response.Headers.Add("Set-Cookie", "RACENET-REFRESH-TOKEN=refresh-9; Path=/; Secure; HttpOnly");
            return response;
        });
        _http.Json(FakeHttp.Tokens("access-2"));

        await _tokens.GetAsync(default);
        await _tokens.RenewAsync(default);

        Assert.Equal("RACENET-REFRESH-TOKEN=refresh-9", string.Join(";", _http.Sent[1].Request.Headers.GetValues("Cookie")));
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, "RaceNet did not accept the token", RenewalFailure.Refused)]
    [InlineData(HttpStatusCode.Unauthorized, "RaceNet did not accept the token", RenewalFailure.Refused)]
    [InlineData(HttpStatusCode.Forbidden, "RaceNet did not accept the token", RenewalFailure.Refused)]
    [InlineData(HttpStatusCode.InternalServerError, "RaceNet answered 500 to the sign-in renewal", RenewalFailure.BadAnswer)]
    public async Task A_refused_renewal_gives_no_token_and_says_why(HttpStatusCode status, string reason, RenewalFailure kind)
    {
        _tokens.SetRefreshToken("refresh-1");
        _http.Status(status);

        var failure = await _tokens.GetAsync(default);
        Assert.Equal(reason, failure.Error);
        Assert.Equal(kind, failure.Failure);
        Assert.Null(failure.AccessToken);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"access_token":null}""")]
    [InlineData("""{"access_token":42}""")]
    [InlineData("")]
    public async Task An_unreadable_answer_gives_no_token(string body)
    {
        _tokens.SetRefreshToken("refresh-1");
        _http.Json(body);

        var renewal = await _tokens.GetAsync(default);
        Assert.Null(renewal.AccessToken);
        Assert.Equal("RaceNet's sign-in renewal had no access token in it", renewal.Error);
        Assert.Equal(RenewalFailure.BadAnswer, renewal.Failure);
    }

    [Fact]
    public async Task A_network_failure_gives_no_token_and_no_exception()
    {
        _tokens.SetRefreshToken("refresh-1");
        _http.Throw(new HttpRequestException("no route"));

        var renewal = await _tokens.GetAsync(default);
        Assert.Null(renewal.AccessToken);
        Assert.Equal("RaceNet could not be reached to renew the sign-in (HttpRequestException)", renewal.Error);
        Assert.Equal(RenewalFailure.Unreachable, renewal.Failure);
    }

    [Fact]
    public async Task Without_a_refresh_token_nothing_is_sent()
    {
        Assert.Null((await _tokens.GetAsync(default)).AccessToken);
        Assert.Empty(_http.Sent);
        Assert.False(_tokens.HasRefreshToken);
    }

    [Fact]
    public async Task No_error_message_carries_the_token()
    {
        _tokens.SetRefreshToken("secret-refresh");
        _http.Status(HttpStatusCode.Forbidden);
        _http.Throw(new HttpRequestException("secret-refresh"));
        _http.Json("""{"access_token":""}""");
        var failures = new List<string>();

        for (var i = 0; i < 3; i++)
            failures.Add((await _tokens.RenewAsync(default)).Error!);

        Assert.Equal(3, failures.Count);
        Assert.All(failures, f => Assert.DoesNotContain("secret", f));
    }

    [Fact]
    public async Task Pasting_a_new_token_drops_the_old_access_token()
    {
        _tokens.SetRefreshToken("refresh-1");
        _http.Json(FakeHttp.Tokens("access-1"));
        _http.Json(FakeHttp.Tokens("access-2"));
        await _tokens.GetAsync(default);

        _tokens.SetRefreshToken("refresh-2");

        Assert.Equal("access-2", (await _tokens.GetAsync(default)).AccessToken);
        Assert.Equal("RACENET-REFRESH-TOKEN=refresh-2", string.Join(";", _http.Sent[1].Request.Headers.GetValues("Cookie")));
    }

    [Fact]
    public async Task A_candidate_token_is_used_only_when_RaceNet_takes_it()
    {
        var rotated = new List<string>();
        _tokens.RefreshTokenRotated += rotated.Add;
        _tokens.SetRefreshToken("fake-refresh-1");
        _http.Json(FakeHttp.Tokens("access-1"));
        await _tokens.GetAsync(default);

        _http.Status(HttpStatusCode.NoContent);
        Assert.Equal("RaceNet did not accept the token", await _tokens.TryAdoptAsync("fake-refresh-stale", default));
        Assert.Equal("fake-refresh-1", _tokens.CurrentRefreshToken);
        Assert.Equal("access-1", (await _tokens.GetAsync(default)).AccessToken);
        Assert.Empty(rotated);

        _http.Json(FakeHttp.Tokens("access-2", "fake-refresh-3"));
        Assert.Null(await _tokens.TryAdoptAsync("fake-refresh-2", default));
        Assert.Equal("RACENET-REFRESH-TOKEN=fake-refresh-2", string.Join(";", _http.Sent[^1].Request.Headers.GetValues("Cookie")));
        Assert.Equal("fake-refresh-3", _tokens.CurrentRefreshToken);
        Assert.Equal("access-2", (await _tokens.GetAsync(default)).AccessToken);
        Assert.Equal(new[] { "fake-refresh-3" }, rotated);
    }

    [Fact]
    public async Task An_adopted_token_is_announced_even_when_RaceNet_sends_no_new_one()
    {
        var rotated = new List<string>();
        _tokens.RefreshTokenRotated += rotated.Add;
        _http.Json(FakeHttp.Tokens("access-1"));

        Assert.Null(await _tokens.TryAdoptAsync(" fake-refresh-1 ", default));

        Assert.Equal(new[] { "fake-refresh-1" }, rotated);
        Assert.True(_tokens.HasRefreshToken);
    }

    [Fact]
    public async Task A_candidate_that_cannot_be_checked_says_why_and_sends_nothing_when_blank()
    {
        Assert.Equal("That does not look like a RaceNet refresh token", await _tokens.TryAdoptAsync("  ", default));
        Assert.Empty(_http.Sent);

        _http.Throw(new HttpRequestException("no route"));
        Assert.Equal("RaceNet could not be reached to renew the sign-in (HttpRequestException)", await _tokens.TryAdoptAsync("fake-refresh-1", default));
        Assert.False(_tokens.HasRefreshToken);
    }

    [Fact]
    public async Task Without_a_token_the_failure_is_no_token()
    {
        var renewal = await _tokens.RenewAsync(default);

        Assert.Null(renewal.AccessToken);
        Assert.Equal(RenewalFailure.NoToken, renewal.Failure);
    }

    [Fact]
    public async Task A_renewal_returns_its_failure_and_the_next_one_can_succeed()
    {
        _tokens.SetRefreshToken("refresh-1");
        _http.Status(HttpStatusCode.Forbidden);
        _http.Json(FakeHttp.Tokens("access-1"));

        var refused = await _tokens.RenewAsync(default);
        var renewed = await _tokens.RenewAsync(default);

        Assert.Equal(RenewalFailure.Refused, refused.Failure);
        Assert.Equal("access-1", renewed.AccessToken);
        Assert.Equal(RenewalFailure.None, renewed.Failure);
        Assert.Null(renewed.Error);
        Assert.True(_tokens.HoldsAccessToken);
    }

    [Theory]
    [InlineData("  eyJabc  ", "eyJabc")]
    [InlineData("\"eyJabc\"", "eyJabc")]
    [InlineData("RACENET-REFRESH-TOKEN=eyJabc", "eyJabc")]
    [InlineData("RACENET-REFRESH-TOKEN=eyJabc; Path=/; HttpOnly", "eyJabc")]
    [InlineData("eyJ abc", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void A_cookie_value_is_cleaned_of_what_it_can_bring_along(string? value, string? token)
    {
        Assert.Equal(token, RaceNetTokenProvider.Clean(value));
    }
}
