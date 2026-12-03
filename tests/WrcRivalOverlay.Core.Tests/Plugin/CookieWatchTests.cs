using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

public class CookieWatchTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
    private static readonly Uri Home = new("https://racenet.com/");
    private static readonly Uri Callback = new("https://racenet.com/oauthCallback?code=fake-code");
    private static readonly Uri EaLogin = new("https://signin.ea.com/p/juno/login");

    private static BrowserCookie Refresh(string value, string domain = "web-api.racenet.com", DateTimeOffset? expires = null) =>
        new(RaceNetTokenProvider.CookieName, value, domain, expires);

    [Fact]
    public void Takes_the_cookie_once_racenet_has_shown_it_for_two_seconds()
    {
        var watch = new CookieWatch();
        var cookies = new[] { Refresh("fake-refresh-1") };

        Assert.Null(watch.Observe(Now, Home, cookies));
        Assert.Null(watch.Observe(Now.AddSeconds(1), Home, cookies));
        Assert.Equal("fake-refresh-1", watch.Observe(Now.AddSeconds(2), Home, cookies));
    }

    [Fact]
    public void A_cookie_that_changes_starts_the_wait_again()
    {
        var watch = new CookieWatch();
        watch.Observe(Now, Home, new[] { Refresh("fake-refresh-1") });

        Assert.Null(watch.Observe(Now.AddSeconds(2), Home, new[] { Refresh("fake-refresh-2") }));
        Assert.Null(watch.Observe(Now.AddSeconds(3), Home, new[] { Refresh("fake-refresh-2") }));
        Assert.Equal("fake-refresh-2", watch.Observe(Now.AddSeconds(4), Home, new[] { Refresh("fake-refresh-2") }));
    }

    [Fact]
    public void Nothing_is_taken_on_EA_pages_or_on_the_callback_where_the_code_is_still_being_exchanged()
    {
        var watch = new CookieWatch();
        var cookies = new[] { Refresh("fake-refresh-1") };

        watch.Observe(Now, Callback, cookies);
        Assert.Null(watch.Observe(Now.AddSeconds(5), Callback, cookies));
        Assert.Null(watch.Observe(Now.AddSeconds(10), EaLogin, cookies));
        Assert.Null(watch.Observe(Now.AddSeconds(11), null, cookies));
        Assert.Null(watch.Observe(Now.AddSeconds(12), Home, cookies));
        Assert.Equal("fake-refresh-1", watch.Observe(Now.AddSeconds(14), Home, cookies));
    }

    [Fact]
    public void A_rejected_token_is_never_offered_again()
    {
        var watch = new CookieWatch();
        var cookies = new[] { Refresh("fake-refresh-stale") };
        watch.Observe(Now, Home, cookies);
        Assert.Equal("fake-refresh-stale", watch.Observe(Now.AddSeconds(2), Home, cookies));

        watch.Reject("fake-refresh-stale");

        Assert.Null(watch.Observe(Now.AddSeconds(4), Home, cookies));
        Assert.Null(watch.Observe(Now.AddSeconds(9), Home, cookies));
        var fresh = new[] { Refresh("fake-refresh-stale"), Refresh("fake-refresh-new") };
        watch.Observe(Now.AddSeconds(10), Home, fresh);
        Assert.Equal("fake-refresh-new", watch.Observe(Now.AddSeconds(12), Home, fresh));
    }

    [Theory]
    [InlineData("https://racenet.com/ea_sports_wrc/clubs/", true)]
    [InlineData("https://www.racenet.com/", true)]
    [InlineData("https://racenet.com/oauthCallback?code=x", false)]
    [InlineData("https://racenet.com/OAUTHCALLBACK", false)]
    [InlineData("http://racenet.com/", false)]
    [InlineData("https://accounts.ea.com/connect/auth", false)]
    [InlineData("https://racenet.com.example.org/", false)]
    [InlineData("about:blank", false)]
    public void Knows_a_racenet_page(string url, bool isRaceNet)
    {
        Assert.Equal(isRaceNet, CookieWatch.IsRaceNetPage(new Uri(url)));
    }

    [Fact]
    public void Picks_only_the_refresh_cookie_of_racenet_that_is_still_alive()
    {
        var cookies = new[]
        {
            new BrowserCookie("remid", "fake-ea-cookie", ".ea.com", null),
            Refresh("fake-refresh-other-site", "racenet.com.example.org"),
            Refresh("fake-refresh-ea", ".ea.com"),
            Refresh("fake-refresh-expired", expires: Now.AddMinutes(-1)),
            Refresh(""),
            new BrowserCookie("racenet-refresh-token", "fake-refresh-wrong-case", "web-api.racenet.com", null),
        };
        Assert.Null(CookieWatch.Pick(cookies, Now));

        Assert.Equal("fake-refresh-1", CookieWatch.Pick(cookies.Append(Refresh("fake-refresh-1", ".racenet.com")), Now));
        Assert.Equal("fake-refresh-2", CookieWatch.Pick(cookies.Append(Refresh("fake-refresh-2", expires: Now.AddDays(1))), Now));
    }

    [Fact]
    public void Of_two_jwt_cookies_the_one_that_lasts_longer_wins_and_a_lapsed_one_is_skipped()
    {
        var lapsed = FakeJwt.Expiring(Now.AddHours(-1), "lapsed");
        var older = FakeJwt.Expiring(Now.AddHours(5), "older");
        var newer = FakeJwt.Expiring(Now.AddHours(24), "newer");

        Assert.Equal(newer, CookieWatch.Pick(new[] { Refresh(older), Refresh(newer, ".racenet.com"), Refresh(lapsed) }, Now));
        Assert.Null(CookieWatch.Pick(new[] { Refresh(lapsed) }, Now));
    }
}
