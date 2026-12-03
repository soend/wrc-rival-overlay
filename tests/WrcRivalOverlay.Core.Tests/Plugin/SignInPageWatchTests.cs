using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

/// <summary>The sign-in page watch on a scripted page and a clock that jumps, so its waits take no real time.</summary>
public class SignInPageWatchTests
{
    private static readonly Uri RaceNetHome = new("https://racenet.com/");
    private static readonly Uri EaLogin = new("https://signin.ea.com/p/juno/login?execution=fake-secret");

    private readonly FakeClock _clock = new();
    private readonly FakeSignInPage _page = new();
    private readonly List<string> _log = new();
    private readonly List<string> _offered = new();

    private Task<BrowserOutcome> Run(bool silent, params string[] accepted) =>
        SignInPageWatch.RunAsync(_page, token =>
        {
            _offered.Add(token);
            return Task.FromResult(accepted.Contains(token));
        }, silent, _clock, _log.Add, CancellationToken.None);

    private static BrowserCookie Refresh(string value) => new(RaceNetTokenProvider.CookieName, value, "web-api.racenet.com", null);

    [Fact]
    public async Task A_silent_run_loads_the_sign_in_page_and_takes_a_settled_cookie()
    {
        _page.EachPoll = (page, poll) =>
        {
            page.Source = poll < 3 ? EaLogin : RaceNetHome;
            page.Cookies = poll < 3 ? new() : new() { Refresh("fake-refresh-1") };
        };

        var outcome = await Run(silent: true, "fake-refresh-1");

        Assert.True(outcome.SignedIn);
        Assert.Equal(new[] { "fake-refresh-1" }, _offered);
        Assert.Equal(new[] { SignInPageWatch.SignInUrl, SignInPage.Blank }, _page.Navigations);
    }

    [Fact]
    public async Task A_silent_run_that_stays_on_EA_for_over_12_seconds_wants_the_password()
    {
        var start = _clock.UtcNow;
        _page.EachPoll = (page, _) => page.Source = EaLogin;

        var outcome = await Run(silent: true);

        Assert.False(outcome.SignedIn);
        Assert.Equal("EA asks for the password, at https://signin.ea.com/p/juno/login", outcome.Reason);
        // First seen on EA at the first poll, one second in, and given up on past 12 seconds after that.
        Assert.Equal(14, (_clock.UtcNow - start).TotalSeconds);
        Assert.Empty(_offered);
    }

    [Fact]
    public async Task A_silent_run_with_no_cookie_gives_up_after_45_seconds_and_logs_no_query()
    {
        var start = _clock.UtcNow;
        _page.EachPoll = (page, poll) => page.Source = poll % 10 == 0 ? EaLogin : new Uri("https://racenet.com/?code=fake-secret");

        var outcome = await Run(silent: true);

        Assert.Equal("nothing signed RaceNet in within 45 seconds, last page https://racenet.com/", outcome.Reason);
        Assert.Equal(46, (_clock.UtcNow - start).TotalSeconds);
        Assert.DoesNotContain("fake-secret", outcome.Reason);
    }

    [Fact]
    public async Task A_refused_token_is_never_offered_again_and_the_page_goes_back_to_sign_in()
    {
        _page.Source = RaceNetHome;
        _page.EachPoll = (page, poll) => page.Cookies = poll < 6
            ? new() { Refresh("fake-refused") }
            : new() { Refresh("fake-refused"), Refresh("fake-good") };

        var outcome = await Run(silent: false, "fake-good");

        Assert.True(outcome.SignedIn);
        Assert.Equal(new[] { "fake-refused", "fake-good" }, _offered);
        Assert.Equal(new[] { SignInPage.Blank, SignInPageWatch.SignInUrl, SignInPage.Blank }, _page.Navigations);
        Assert.Contains("RaceNet did not take that sign-in. Sign in with your EA account again.", _page.Said);
        Assert.Contains("WebView2: RaceNet refused the profile's token. Asking the Driver to sign in again.", _log);
    }

    [Fact]
    public async Task A_cookie_that_keeps_changing_is_not_taken_until_it_settles()
    {
        _page.Source = RaceNetHome;
        _page.EachPoll = (page, poll) => page.Cookies = new() { Refresh(poll < 5 ? "fake-moving-" + poll : "fake-settled") };

        var outcome = await Run(silent: false, "fake-settled");

        Assert.True(outcome.SignedIn);
        Assert.Equal(new[] { "fake-settled" }, _offered);
    }

    [Fact]
    public async Task Closing_the_window_ends_the_watch()
    {
        _page.EachPoll = (page, poll) => page.Closed = poll == 3;

        var outcome = await Run(silent: false);

        Assert.Same(BrowserOutcome.Closed, outcome);
        Assert.Empty(_page.Navigations);
    }

    [Fact]
    public async Task The_window_never_gives_up_on_its_own()
    {
        var start = _clock.UtcNow;
        _page.EachPoll = (page, poll) =>
        {
            page.Source = EaLogin;
            page.Closed = poll == 600;
        };

        var outcome = await Run(silent: false);

        Assert.Same(BrowserOutcome.Closed, outcome);
        Assert.Equal(600, (_clock.UtcNow - start).TotalSeconds);
    }
}

/// <summary>A sign-in page run by a script, called once per poll with the poll's number from 1.</summary>
internal sealed class FakeSignInPage : ISignInPage
{
    private int _polls;
    private bool _closed;

    public Action<FakeSignInPage, int>? EachPoll { get; set; }

    public Uri? Source { get; set; }

    public List<BrowserCookie> Cookies { get; set; } = new();

    public bool Closed { set => _closed = value; }

    public List<string> Navigations { get; } = new();

    public List<string> Said { get; } = new();

    // The watch reads this first on every poll.
    public bool IsClosed
    {
        get
        {
            EachPoll?.Invoke(this, ++_polls);
            return _closed;
        }
    }

    public void Navigate(string address) => Navigations.Add(address);

    public Task<IReadOnlyList<BrowserCookie>> GetCookiesAsync() => Task.FromResult<IReadOnlyList<BrowserCookie>>(Cookies.ToList());

    public void Say(string line) => Said.Add(line);
}
