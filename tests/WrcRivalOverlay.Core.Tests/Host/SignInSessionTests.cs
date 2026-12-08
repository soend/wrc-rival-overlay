using System.Net;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.Core.Tests.Host;

/// <summary>The sign-in from start to sign-out, with RaceNet's renewal scripted and the browser faked.</summary>
public sealed class SignInSessionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wrc-sign-in-" + Guid.NewGuid().ToString("N"));
    private readonly FakeHttp _http = new();
    private readonly FakeClock _clock = new();
    private readonly NameTransport _transport = new();
    private readonly FakeSignInBrowser _browser = new();
    private readonly List<string> _log = new();
    private readonly List<(string Title, string Text)> _notes = new();
    private readonly List<string> _lines = new();
    private readonly RaceNetTokenProvider _tokens;
    private readonly TokenStore _store;
    private SignInSession? _session;

    public SignInSessionTests()
    {
        _tokens = new RaceNetTokenProvider(new HttpClient(_http), _clock);
        _store = new TokenStore(new PluginPaths(_folder).SignInFile, new TokenStoreTests.FakeProtector());
    }

    public void Dispose()
    {
        _session?.Dispose();
        // No log line may ever carry a token.
        Assert.All(_log, line => Assert.DoesNotContain("fake-refresh", line));
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    private SignInSession Session(bool withBrowser = true, string? notificationLead = null)
    {
        _session = new SignInSession(_tokens, _transport, _clock, line =>
            {
                lock (_log)
                    _log.Add(line);
            }, _store, withBrowser ? _browser : null, (title, text) => _notes.Add((title, text)), notificationLead);
        _session.LineChanged += _lines.Add;
        return _session;
    }

    /// <summary>Signs in through the window, with <paramref name="cookie"/> as the profile's refresh cookie.</summary>
    private Task<string> SignIn(SignInSession session, string cookie)
    {
        _browser.WindowCookies.Enqueue(cookie);
        return session.SignInWithWindowAsync();
    }

    private static string Cookie(HttpRequestMessage request) => string.Join(";", request.Headers.GetValues("Cookie"));

    [Fact]
    public async Task At_start_a_stored_token_is_renewed_once_and_the_rotated_one_is_stored()
    {
        _store.Save("fake-refresh-1", _clock.UtcNow);
        _http.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));
        _transport.Name = "Driver";
        var session = Session();

        await session.CheckAtStartAsync();

        Assert.Equal("RACENET-REFRESH-TOKEN=fake-refresh-1", Cookie(Assert.Single(_http.Sent).Request));
        Assert.Equal(SignInPhase.SignedIn, session.Phase);
        Assert.Equal("Signed in as Driver.", session.Line);
        Assert.Equal(new[] { "Checking the sign-in with RaceNet.", "Signed in as Driver." }, _lines);
        Assert.Equal("fake-refresh-2", _store.Load().RefreshToken);
        Assert.Equal(_clock.UtcNow + RenewalSchedule.Interval, session.Schedule.NextAt);
        Assert.Contains(_log, l => l.StartsWith("Sign-in: loaded the stored sign-in, saved 2026-10-16 12:23 UTC", StringComparison.Ordinal));
        Assert.Empty(_notes);
    }

    [Fact]
    public async Task Starting_again_runs_no_second_check()
    {
        _store.Save("fake-refresh-1", _clock.UtcNow);
        _http.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));
        var session = Session();

        session.Start();
        var until = DateTime.UtcNow.AddSeconds(10);
        while (session.Phase != SignInPhase.SignedIn && DateTime.UtcNow < until)
            await Task.Delay(10);
        session.Start();
        await Task.Delay(100);

        Assert.Equal(SignInPhase.SignedIn, session.Phase);
        Assert.Single(_http.Sent);
    }

    [Fact]
    public async Task The_buttons_follow_where_the_sign_in_stands()
    {
        var session = Session();
        Assert.True(session.CanSignIn);
        Assert.False(session.CanSignOut);

        bool? signInDuring = null, signOutDuring = null;
        _browser.WindowCookies.Enqueue("fake-refresh-1");
        _browser.BeforeEachCookie = () =>
        {
            signInDuring = session.CanSignIn;
            signOutDuring = session.CanSignOut;
        };
        _http.Json(FakeHttp.Tokens("access-1"));
        await session.SignInWithWindowAsync();

        Assert.False(signInDuring);
        Assert.False(signOutDuring);
        Assert.False(session.CanSignIn);
        Assert.True(session.CanSignOut);
        Assert.False(Session(withBrowser: false).CanSignIn);
    }

    [Fact]
    public async Task At_start_without_a_stored_token_nothing_is_sent()
    {
        var session = Session();

        await session.CheckAtStartAsync();

        Assert.Empty(_http.Sent);
        Assert.Equal(SignInPhase.SignedOut, session.Phase);
        Assert.Equal(SignInText.NotSignedIn, session.Line);
        Assert.Contains(_log, l => l.StartsWith("Sign-in: no stored sign-in in ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_check_at_start_renews_even_with_an_access_token_in_memory()
    {
        // SimHub rebuilds the plugins on a game change, and the token provider outlives that.
        _http.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));
        await _tokens.TryAdoptAsync("fake-refresh-1", default);
        _http.Json(FakeHttp.Tokens("access-2", "fake-refresh-3"));
        var session = Session();
        Assert.Equal(SignInPhase.SignedIn, session.Phase);

        await session.CheckAtStartAsync();

        Assert.Equal(2, _http.Sent.Count);
        Assert.Equal("RACENET-REFRESH-TOKEN=fake-refresh-2", Cookie(_http.Sent[1].Request));
        Assert.Equal("fake-refresh-3", _store.Load().RefreshToken);
    }

    [Fact]
    public async Task A_stored_file_that_cannot_be_read_is_logged_and_counts_as_signed_out()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_store.FilePath)!);
        File.WriteAllText(_store.FilePath, "not protected");
        var session = Session();

        await session.CheckAtStartAsync();

        Assert.Equal(SignInPhase.SignedOut, session.Phase);
        Assert.Contains(_log, l => l.StartsWith("Sign-in: the stored sign-in could not be decrypted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_lapsed_stored_token_is_renewed_silently_through_the_browser_profile()
    {
        _store.Save("fake-refresh-old", _clock.UtcNow);
        _http.Status(HttpStatusCode.NoContent);
        // The profile first still shows the old cookie, then EA's session signs RaceNet in again.
        _browser.SilentCookies.Enqueue("fake-refresh-old");
        _browser.SilentCookies.Enqueue("fake-refresh-new");
        _http.Status(HttpStatusCode.NoContent);
        _http.Json(FakeHttp.Tokens("access-1", "fake-refresh-new-2"));
        var session = Session();

        await session.CheckAtStartAsync();

        Assert.Equal(1, _browser.SilentRuns);
        Assert.Equal(SignInPhase.SignedIn, session.Phase);
        Assert.Contains(SignInText.Describe(SignInPhase.RenewingSilently, null), _lines);
        Assert.Equal("RACENET-REFRESH-TOKEN=fake-refresh-new", Cookie(_http.Sent[2].Request));
        Assert.Equal("fake-refresh-new-2", _store.Load().RefreshToken);
        Assert.Contains("Sign-in: silent renewal worked.", _log);
        Assert.Empty(_notes);
    }

    [Fact]
    public async Task When_silent_renewal_fails_the_Driver_is_asked_once_by_notification()
    {
        _store.Save("fake-refresh-old", _clock.UtcNow);
        _http.Status(HttpStatusCode.NoContent);
        _browser.SilentEnd = BrowserOutcome.Failed("EA asked for the password");
        var session = Session();

        await session.CheckAtStartAsync();

        Assert.Equal(SignInPhase.NeedsSignIn, session.Phase);
        Assert.Equal("Sign in again: RaceNet did not accept the token.", session.Line);
        var note = Assert.Single(_notes);
        Assert.Equal(SignInSession.NotificationTitle, note.Title);
        Assert.Contains("Sign in to RaceNet", note.Text);
        Assert.Contains("Sign-in: silent renewal failed: EA asked for the password.", _log);

        // A second failed try in the same spell raises no second notification.
        _http.Status(HttpStatusCode.NoContent);
        await session.CheckAtStartAsync();
        Assert.Single(_notes);
        Assert.Equal(2, _browser.SilentRuns);
    }

    [Fact]
    public async Task The_plugins_notification_says_where_to_sign_in_and_why()
    {
        _store.Save("fake-refresh-old", _clock.UtcNow);
        _http.Status(HttpStatusCode.Unauthorized);
        var session = Session(withBrowser: false);

        await session.CheckAtStartAsync();

        Assert.Equal("Open SimHub, WRC rival tower, and use Sign in to RaceNet. RaceNet did not accept the token.",
            Assert.Single(_notes).Text);
    }

    [Fact]
    public async Task The_app_gives_its_own_lead_for_the_notification()
    {
        _store.Save("fake-refresh-old", _clock.UtcNow);
        _http.Status(HttpStatusCode.Unauthorized);
        var session = Session(withBrowser: false, notificationLead: SignInSession.AppNotificationLead);

        await session.CheckAtStartAsync();

        Assert.Equal("Open WRC rival tower and use Sign in to RaceNet. RaceNet did not accept the token.",
            Assert.Single(_notes).Text);
    }

    [Fact]
    public async Task Without_the_browser_a_lapsed_token_goes_straight_to_sign_in_again()
    {
        _store.Save("fake-refresh-old", _clock.UtcNow);
        _http.Status(HttpStatusCode.Unauthorized);
        var session = Session(withBrowser: false);

        await session.CheckAtStartAsync();

        Assert.Equal(SignInPhase.NeedsSignIn, session.Phase);
        Assert.Single(_notes);
        Assert.False(session.HasBrowser);
    }

    [Fact]
    public async Task The_timer_renews_every_three_hours_and_stores_each_new_token()
    {
        var session = Session();
        _http.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));
        await SignIn(session, "fake-refresh-1");

        _clock.Advance(TimeSpan.FromHours(3) - TimeSpan.FromMinutes(1));
        await session.TickAsync();
        Assert.Single(_http.Sent);

        _clock.Advance(TimeSpan.FromMinutes(1));
        _http.Json(FakeHttp.Tokens("access-2", "fake-refresh-3"));
        await session.TickAsync();

        Assert.Equal(2, _http.Sent.Count);
        Assert.Equal("RACENET-REFRESH-TOKEN=fake-refresh-2", Cookie(_http.Sent[1].Request));
        Assert.Equal("fake-refresh-3", _store.Load().RefreshToken);
        Assert.Equal(_clock.UtcNow + RenewalSchedule.Interval, session.Schedule.NextAt);
        Assert.Equal(SignInPhase.SignedIn, session.Phase);
    }

    [Fact]
    public async Task Renewing_every_three_hours_keeps_a_24_hour_token_alive_for_two_days()
    {
        var session = Session();
        _http.Json(FakeHttp.Tokens("access-0", FakeJwt.Expiring(_clock.UtcNow.AddHours(24), "fake-refresh-0")));
        await SignIn(session, FakeJwt.Expiring(_clock.UtcNow.AddHours(20), "fake-refresh-first"));

        for (var i = 1; i <= 48 * 60; i++)
        {
            if (session.Schedule.IsDue(_clock.UtcNow.AddMinutes(1)))
                _http.Json(FakeHttp.Tokens("access-" + i, FakeJwt.Expiring(_clock.UtcNow.AddMinutes(1).AddHours(24), "fake-refresh-" + i)));
            _clock.Advance(TimeSpan.FromMinutes(1));
            await session.TickAsync();
            Assert.True(RefreshTokenExpiry.Of(_tokens.CurrentRefreshToken) > _clock.UtcNow.AddHours(20));
        }

        Assert.Equal(SignInPhase.SignedIn, session.Phase);
        Assert.Equal(1 + 48 * 60 / 180, _http.Sent.Count);
    }

    [Fact]
    public async Task A_renewal_that_cannot_reach_RaceNet_keeps_the_token_and_retries()
    {
        var session = Session();
        _http.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));
        await SignIn(session, "fake-refresh-1");
        _clock.Advance(RenewalSchedule.Interval);
        _http.Throw(new HttpRequestException("no route"));

        await session.TickAsync();

        Assert.Equal(SignInPhase.Retrying, session.Phase);
        Assert.Equal("Signed in, but the last renewal failed: RaceNet could not be reached to renew the sign-in (HttpRequestException). "
                     + "Trying again in a minute.", session.Line);
        Assert.Empty(_notes);
        Assert.Equal(0, _browser.SilentRuns);

        _clock.Advance(TimeSpan.FromMinutes(1));
        _http.Json(FakeHttp.Tokens("access-2", "fake-refresh-3"));
        await session.TickAsync();

        Assert.Equal(SignInPhase.SignedIn, session.Phase);
        Assert.Equal("fake-refresh-3", _store.Load().RefreshToken);
    }

    [Fact]
    public async Task A_background_renewal_RaceNet_refuses_tries_the_browser_profile()
    {
        var session = Session();
        _http.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));
        await SignIn(session, "fake-refresh-1");
        _clock.Advance(RenewalSchedule.Interval);
        _http.Status(HttpStatusCode.NoContent);
        _browser.SilentCookies.Enqueue("fake-refresh-from-profile");
        _http.Json(FakeHttp.Tokens("access-2", "fake-refresh-4"));

        await session.TickAsync();

        Assert.Equal(1, _browser.SilentRuns);
        Assert.Equal(SignInPhase.SignedIn, session.Phase);
        Assert.Equal("fake-refresh-4", _store.Load().RefreshToken);
    }

    [Fact]
    public async Task A_renewal_the_RaceNet_client_asked_for_that_is_refused_is_handled_in_the_background()
    {
        var session = Session();
        _http.Json(FakeHttp.Tokens("access-1"));
        await SignIn(session, "fake-refresh-1");
        _http.Status(HttpStatusCode.NoContent);
        _browser.SilentEnd = BrowserOutcome.Failed("timed out");

        Assert.Null(await session.RenewAccessTokenAsync(default));

        var until = DateTime.UtcNow.AddSeconds(10);
        while (session.Phase != SignInPhase.NeedsSignIn && DateTime.UtcNow < until)
            await Task.Delay(10);
        Assert.Equal(SignInPhase.NeedsSignIn, session.Phase);
        Assert.Equal(1, _browser.SilentRuns);
        Assert.Single(_notes);
    }

    [Fact]
    public async Task The_window_signs_in_with_the_first_cookie_RaceNet_accepts()
    {
        var session = Session();
        _transport.Name = "Driver";
        _browser.WindowCookies.Enqueue("fake-refresh-stale");
        _browser.WindowCookies.Enqueue("fake-refresh-1");
        _http.Status(HttpStatusCode.NoContent);
        _http.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));

        var line = await session.SignInWithWindowAsync();

        Assert.Equal("Signed in as Driver.", line);
        Assert.Equal(SignInText.Describe(SignInPhase.WaitingForWindow, null), _lines[0]);
        Assert.Equal(new[] { false, true }, _browser.Answers);
        Assert.Equal("fake-refresh-2", _store.Load().RefreshToken);
        Assert.Equal("access-1", _transport.Token);
        Assert.Contains("Sign-in: signed in through the window.", _log);
    }

    [Fact]
    public async Task Closing_the_window_puts_the_line_back()
    {
        var session = Session();
        _http.Json(FakeHttp.Tokens("access-1"));
        await SignIn(session, "fake-refresh-1");
        var before = session.Line;

        Assert.Equal(before, await session.SignInWithWindowAsync());
        Assert.Equal(SignInPhase.SignedIn, session.Phase);
        Assert.Equal("fake-refresh-1", _tokens.CurrentRefreshToken);
    }

    [Fact]
    public async Task A_window_that_does_not_work_says_why_and_keeps_a_working_sign_in()
    {
        var session = Session();
        _http.Json(FakeHttp.Tokens("access-1"));
        await SignIn(session, "fake-refresh-1");
        _browser.WindowEnd = BrowserOutcome.Failed("The WebView2 runtime is not installed");

        var line = await session.SignInWithWindowAsync();

        Assert.Equal("The sign-in window did not work: The WebView2 runtime is not installed. The current sign-in is kept.", line);
        Assert.Equal(line, session.Line);
        Assert.Equal(SignInPhase.SignedIn, session.Phase);
    }

    [Fact]
    public async Task A_browser_that_throws_is_a_failure_not_a_crash()
    {
        var session = Session();
        _browser.Throw = new InvalidOperationException("no dispatcher");

        var line = await session.SignInWithWindowAsync();

        Assert.Equal("The sign-in window did not work: InvalidOperationException: no dispatcher.", line);
        Assert.Equal(SignInPhase.SignedOut, session.Phase);
    }

    [Fact]
    public async Task Without_a_browser_the_window_is_not_offered()
    {
        var session = Session(withBrowser: false);
        Assert.Equal("The sign-in window is not available.", await session.SignInWithWindowAsync());
    }

    [Fact]
    public async Task A_cookie_RaceNet_refuses_keeps_the_current_sign_in()
    {
        var session = Session();
        _http.Json(FakeHttp.Tokens("access-1"));
        await SignIn(session, "fake-refresh-1");
        var before = session.Line;
        _http.Status(HttpStatusCode.NoContent);

        Assert.Equal(before, await SignIn(session, "fake-refresh-bad"));

        Assert.Equal(SignInPhase.SignedIn, session.Phase);
        Assert.Equal("fake-refresh-1", _store.Load().RefreshToken);
    }

    [Fact]
    public async Task Signing_out_forgets_the_token_deletes_the_file_and_clears_the_profile()
    {
        var session = Session();
        _transport.Name = "Driver";
        _http.Json(FakeHttp.Tokens("access-1"));
        await SignIn(session, "fake-refresh-1");
        Assert.True(File.Exists(_store.FilePath));

        _http.Status(HttpStatusCode.OK);
        var line = await session.SignOutAsync();

        var logout = _http.Sent[^1];
        Assert.Equal(HttpMethod.Post, logout.Request.Method);
        Assert.Equal(RaceNetTokenProvider.LogoutUri, logout.Request.RequestUri);
        Assert.Equal("{}", logout.Body);
        Assert.StartsWith("RACENET-REFRESH-TOKEN=fake-refresh-", Cookie(logout.Request));
        Assert.StartsWith("Bearer ", Assert.Single(logout.Request.Headers.GetValues("Authorization")));
        Assert.Equal(SignInText.NotSignedIn, line);
        Assert.False(_tokens.HasRefreshToken);
        Assert.False(File.Exists(_store.FilePath));
        Assert.Equal(1, _browser.Clears);
        Assert.Null(session.AccountName);
        Assert.Null(session.Schedule.NextAt);
    }

    [Theory]
    [InlineData(true, "RaceNet answered 500 to the sign-out")]
    [InlineData(false, "RaceNet could not be reached to sign out (HttpRequestException)")]
    public async Task A_RaceNet_that_was_not_told_still_signs_out_here_and_says_so(bool answers, string reason)
    {
        _store.Save("fake-refresh-1", _clock.UtcNow);
        _tokens.SetRefreshToken("fake-refresh-1");
        var session = Session();
        if (answers)
            _http.Status(HttpStatusCode.InternalServerError);
        else
            _http.Throw(new HttpRequestException("offline"));

        var line = await session.SignOutAsync();

        Assert.Equal(SignInText.NotSignedIn + " Signed out, but the old token works until it runs out, because " + reason + ".", line);
        Assert.False(_tokens.HasRefreshToken);
        Assert.False(File.Exists(_store.FilePath));
        Assert.Equal(1, _browser.Clears);
        // Only the cookie went along: no access token was held.
        Assert.False(_http.Sent[^1].Request.Headers.Contains("Authorization"));
    }

    [Fact]
    public async Task Signing_out_with_no_sign_in_asks_RaceNet_nothing()
    {
        var session = Session();

        await session.SignOutAsync();

        Assert.Empty(_http.Sent);
    }

    [Fact]
    public async Task A_profile_that_cannot_be_cleared_is_said_on_sign_out()
    {
        var session = Session();
        _browser.ClearProblem = "the WebView2 runtime is not installed";

        var line = await session.SignOutAsync();

        Assert.Equal(SignInText.NotSignedIn + " Signed out, but the sign-in window's cookies could not be cleared: the WebView2 runtime is not installed.", line);
    }

    /// <summary>Signs in through the window with a token that rotates to <paramref name="rotated"/>, as Driver.</summary>
    private async Task<SignInSession> SignedIn(string rotated = "fake-refresh-2")
    {
        var session = Session();
        _transport.Name = "Driver";
        _http.Json(FakeHttp.Tokens("access-1", rotated));
        await SignIn(session, "fake-refresh-1");
        Assert.Equal(SignInPhase.SignedIn, session.Phase);
        return session;
    }

    private static async Task Eventually(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > until)
                throw new TimeoutException("The condition did not come true in time.");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task A_suspended_session_does_not_renew_and_offers_no_buttons()
    {
        var session = await SignedIn();

        await session.SuspendAsync();
        _clock.Advance(TimeSpan.FromHours(4));
        await session.TickAsync();
        var line = await session.SignInWithWindowAsync();
        var signOut = await session.SignOutAsync();
        var access = await session.GetAccessTokenAsync(CancellationToken.None);

        Assert.True(session.IsSuspended);
        Assert.Single(_http.Sent);
        Assert.Null(access);
        Assert.False(session.CanSignIn);
        Assert.False(session.CanSignOut);
        Assert.Equal(session.Line, line);
        Assert.Equal(session.Line, signOut);
        Assert.True(_tokens.HasRefreshToken);
        Assert.Equal(0, _browser.Clears);
    }

    [Fact]
    public async Task Suspending_saves_the_token()
    {
        var session = await SignedIn();
        _store.Delete();

        await session.SuspendAsync();

        Assert.Equal("fake-refresh-2", _store.Load().RefreshToken);
    }

    [Fact]
    public async Task Suspending_a_session_that_holds_no_token_leaves_the_stored_one_alone()
    {
        _store.Save("fake-refresh-other", _clock.UtcNow);
        var session = Session();

        await session.SuspendAsync();

        Assert.Equal("fake-refresh-other", _store.Load().RefreshToken);
        Assert.Empty(_http.Sent);
    }

    [Fact]
    public async Task Suspending_twice_does_not_save_over_what_the_other_host_stored_since()
    {
        var session = await SignedIn();
        await session.SuspendAsync();
        _store.Save("fake-refresh-other", _clock.UtcNow);

        await session.SuspendAsync();

        Assert.Equal("fake-refresh-other", _store.Load().RefreshToken);
    }

    [Fact]
    public async Task Suspending_lets_a_renewal_under_way_finish_and_saves_its_token()
    {
        var session = await SignedIn();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _http.HoldAnswers = release.Task;
        _http.Json(FakeHttp.Tokens("access-2", "fake-refresh-3"));
        _clock.Advance(RenewalSchedule.Interval);

        var renewal = session.TickAsync();
        await Eventually(() => _http.Sent.Count == 2);
        var suspend = session.SuspendAsync();
        await Task.Delay(50);
        Assert.False(suspend.IsCompleted);

        release.SetResult();
        await suspend;
        await renewal;

        Assert.Equal(SignInPhase.SignedIn, session.Phase);
        Assert.Equal("fake-refresh-3", _store.Load().RefreshToken);
    }

    [Fact]
    public async Task Suspending_lets_a_renewal_the_RaceNet_client_asked_for_finish_and_saves_its_token()
    {
        var session = await SignedIn();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _http.HoldAnswers = release.Task;
        _http.Json(FakeHttp.Tokens("access-2", "fake-refresh-3"));

        var renewal = session.RenewAccessTokenAsync(CancellationToken.None);
        await Eventually(() => _http.Sent.Count == 2);
        var suspend = session.SuspendAsync();
        await Task.Delay(50);
        Assert.False(suspend.IsCompleted);

        release.SetResult();
        await suspend;

        Assert.Equal("access-2", await renewal);
        Assert.Equal("fake-refresh-3", _store.Load().RefreshToken);
    }

    [Fact]
    public async Task A_client_renewal_that_reaches_the_tokens_after_suspending_sends_nothing()
    {
        var session = await SignedIn();
        await session.SuspendAsync();
        _store.Save("fake-refresh-other", _clock.UtcNow);

        // A client call that passed the session's own check just before the suspension.
        var renewal = await _tokens.RenewAsync(CancellationToken.None);

        Assert.Null(renewal.AccessToken);
        Assert.Single(_http.Sent);
        Assert.Equal("fake-refresh-other", _store.Load().RefreshToken);

        _http.Json(FakeHttp.Tokens("access-2"));
        await session.ResumeAsync();
        Assert.Equal("access-2", await session.GetAccessTokenAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Suspending_closes_an_open_sign_in_window_and_puts_the_line_back()
    {
        var session = Session();
        _browser.StayOpen = true;
        var window = session.SignInWithWindowAsync();
        await _browser.Opened.Task;
        Assert.Equal(SignInPhase.WaitingForWindow, session.Phase);

        await session.SuspendAsync();
        await window.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(SignInPhase.SignedOut, session.Phase);
        Assert.Equal(SignInText.NotSignedIn, session.Line);
        Assert.Empty(_notes);
    }

    [Fact]
    public async Task Suspending_stops_a_silent_renewal_without_asking_the_Driver()
    {
        _store.Save("fake-refresh-old", _clock.UtcNow);
        _http.Status(HttpStatusCode.NoContent);
        _browser.StayOpen = true;
        var session = Session();
        var check = session.CheckAtStartAsync();
        await _browser.Opened.Task;

        await session.SuspendAsync();
        await check.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Empty(_notes);
        Assert.Equal(1, _browser.SilentRuns);
    }

    [Fact]
    public async Task Starting_a_suspended_session_checks_nothing_until_it_resumes()
    {
        _store.Save("fake-refresh-1", _clock.UtcNow);
        var session = Session();
        await session.SuspendAsync();

        session.Start();
        await Task.Delay(100);
        Assert.Empty(_http.Sent);
        Assert.Equal(SignInPhase.SignedOut, session.Phase);

        _http.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));
        await session.ResumeAsync();
        await Eventually(() => session.Phase == SignInPhase.SignedIn);

        Assert.Equal("RACENET-REFRESH-TOKEN=fake-refresh-1", Cookie(Assert.Single(_http.Sent).Request));
        Assert.False(session.IsSuspended);
    }

    [Fact]
    public async Task Resuming_loads_the_token_the_other_host_stored_and_checks_it()
    {
        var session = await SignedIn();
        _http.Json(FakeHttp.Tokens("access-2", "fake-refresh-3"));
        session.Start();
        await Eventually(() => session.Phase == SignInPhase.SignedIn && _http.Sent.Count == 2);
        await session.SuspendAsync();
        _http.Sent.Clear();
        _store.Save("fake-refresh-other", _clock.UtcNow);
        _transport.Name = "Other";
        _http.Json(FakeHttp.Tokens("access-9", "fake-refresh-10"));

        await session.ResumeAsync();
        await Eventually(() => session.Phase == SignInPhase.SignedIn && session.AccountName == "Other");

        Assert.Equal("RACENET-REFRESH-TOKEN=fake-refresh-other", Cookie(Assert.Single(_http.Sent).Request));
        Assert.Equal("fake-refresh-10", _store.Load().RefreshToken);
        Assert.True(session.CanSignOut);
    }

    [Fact]
    public async Task Resuming_when_the_other_host_signed_out_forgets_the_token_and_the_name()
    {
        var session = await SignedIn();
        await session.SuspendAsync();
        _store.Delete();

        await session.ResumeAsync();

        Assert.False(_tokens.HasRefreshToken);
        Assert.Null(session.AccountName);
        Assert.Equal(SignInPhase.SignedOut, session.Phase);
        Assert.Equal(SignInText.NotSignedIn, session.Line);
        Assert.Null(session.Schedule.NextAt);
        Assert.Single(_http.Sent);
    }

    [Fact]
    public async Task Resuming_signed_out_says_so_once_the_buttons_work_again()
    {
        var session = await SignedIn();
        await session.SuspendAsync();
        _store.Delete();
        var seen = new List<(string Line, bool CanSignIn)>();
        session.LineChanged += line => seen.Add((line, session.CanSignIn));

        await session.ResumeAsync();

        Assert.Equal(new[] { (SignInText.NotSignedIn, true) }, seen);
    }

    [Fact]
    public async Task Two_resumes_at_once_reload_and_start_the_timer_once()
    {
        var session = await SignedIn();
        _http.Json(FakeHttp.Tokens("access-2", "fake-refresh-3"));
        session.Start();
        await Eventually(() => _http.Sent.Count == 2 && session.Phase == SignInPhase.SignedIn);
        // A renewal the RaceNet client asked for keeps the suspension from finishing, so both resumes wait for it.
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _http.HoldAnswers = release.Task;
        _http.Json(FakeHttp.Tokens("access-3", "fake-refresh-4"));
        var renewal = session.RenewAccessTokenAsync(CancellationToken.None);
        await Eventually(() => _http.Sent.Count == 3);
        var suspend = session.SuspendAsync();

        var first = session.ResumeAsync();
        var second = session.ResumeAsync();
        _http.Json(FakeHttp.Tokens("access-4", "fake-refresh-5"));
        release.SetResult();
        await Task.WhenAll(suspend, first, second, renewal);

        Assert.Single(_log, l => l == "Sign-in: resumed.");
        Assert.Single(_log, l => l.StartsWith("Sign-in: loaded the stored sign-in again", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Suspending_logs_no_reason_the_session_cannot_know()
    {
        var session = await SignedIn();

        await session.SuspendAsync();

        Assert.Contains("Sign-in: suspended.", _log);
    }

    [Fact]
    public async Task Resuming_a_session_that_was_never_suspended_does_nothing()
    {
        var session = await SignedIn();
        _store.Delete();

        await session.ResumeAsync();

        Assert.True(_tokens.HasRefreshToken);
        Assert.Equal(SignInPhase.SignedIn, session.Phase);
    }

    private sealed class NameTransport : IRaceNetTransport
    {
        public string? Name { get; set; }

        public string? Token { get; private set; }

        public Task<RaceNetResponse> GetAsync(string path, string accessToken, CancellationToken cancellationToken)
        {
            Assert.Equal(AccountName.Path, path);
            Token = accessToken;
            return Task.FromResult(new RaceNetResponse(200, Name == null ? "{}" : "{\"displayName\":\"" + Name + "\"}"));
        }
    }
}
