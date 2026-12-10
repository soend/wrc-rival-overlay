using System.Net;
using System.Net.Sockets;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Telemetry;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Replay;
using WrcRivalOverlay.Web;

namespace WrcRivalOverlay.Core.Tests.Host;

/// <summary>
/// The plugin's wiring without SimHub: a real local server on a free port, the Scandia fixtures for RaceNet and a
/// scripted sign-in.
/// </summary>
public sealed class OverlayHostTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly FakeHttp _signIn = new();
    private readonly Transport _transport = new();
    private readonly HttpClient _http = new();
    private readonly List<PluginSettings> _saved = new();
    private readonly List<int> _portsAsked = new();
    private readonly List<string> _log = new();
    private readonly FakeSignInBrowser _browser = new();
    private readonly SignInSession _session;
    private OverlayHost? _host;

    public OverlayHostTests()
    {
        // Like the plugin's, the session outlives every host made for it.
        _session = new SignInSession(new RaceNetTokenProvider(new HttpClient(_signIn), SystemClock.Instance), _transport,
            SystemClock.Instance, line =>
            {
                lock (_log)
                    _log.Add(line);
            }, browser: _browser);
    }

    public void Dispose()
    {
        _host?.Dispose();
        _session.Dispose();
        _http.Dispose();
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    private readonly string _saves = Path.Combine(Path.GetTempPath(), "overlay-host-saves-" + Guid.NewGuid().ToString("N"));

    private OverlayHost Start(PluginSettings? settings = null, Func<int, IOverlayListener>? listen = null)
    {
        _host = new OverlayHost(settings ?? new PluginSettings(), _transport, _session, SystemClock.Instance,
            listen ?? (port =>
            {
                lock (_portsAsked)
                    _portsAsked.Add(port);
                return new HttpListenerOverlayListener(0);
            }),
            s =>
            {
                lock (_saved)
                    _saved.Add(s);
            },
            line =>
            {
                lock (_log)
                    _log.Add(line);
            },
            savesFolder: _saves);
        _host.Start();
        return _host;
    }

    /// <summary>Signs in through the window, with <paramref name="cookie"/> as the profile's refresh cookie.</summary>
    private Task<string> SignIn(OverlayHost host, string cookie)
    {
        _browser.WindowCookies.Enqueue(cookie);
        return host.SignInWithWindowAsync();
    }

    private Task<string> Get(string path) => _http.GetStringAsync($"http://127.0.0.1:{_host!.Port}{path}");

    private async Task<JObject> StateAsync() => JObject.Parse(await Get("/state"));

    private static async Task Eventually(Func<Task<bool>> condition)
    {
        var until = DateTime.UtcNow + Wait;
        while (!await condition())
        {
            if (DateTime.UtcNow > until)
                throw new TimeoutException("The condition did not come true in time.");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Serves_the_page_and_the_hidden_live_state_on_the_configured_port()
    {
        var host = Start(new PluginSettings { Port = 9123 });

        Assert.Equal(new[] { 9123 }, _portsAsked);
        Assert.Contains("<html", await Get("/"), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("""{"version":1,"phase":"hidden","source":"live","splitSeq":0}""", await Get("/state"));
        Assert.Equal($"http://127.0.0.1:{host.Port}/", host.BrowserSourceAddress);
        Assert.Equal("The game is not in a club rally stage or a Time Trial.", host.StatusLine);
        Assert.Equal(StatusTone.Idle, host.StatusTone);
        Assert.Equal(SignInText.NotSignedIn, host.SignInLine);
    }

    [Fact]
    public async Task The_toggle_flips_the_master_switch_applies_it_and_saves_it_within_a_second()
    {
        var host = Start();
        var changes = new List<bool>();
        host.SettingsChanged += s => changes.Add(s.TowerOn);

        host.ToggleTower();

        Assert.False(host.Settings.TowerOn);
        Assert.Equal(new[] { false }, changes);
        Assert.StartsWith("The tower is switched off. ", host.StatusLine);
        await Eventually(() => Task.FromResult(_saved.Count > 0));
        lock (_saved)
            Assert.False(_saved.Last().TowerOn);

        host.ToggleTower();
        Assert.True(host.Settings.TowerOn);
        Assert.Equal("The game is not in a club rally stage or a Time Trial.", host.StatusLine);
    }

    [Fact]
    public void Settings_are_normalised_on_the_way_in()
    {
        var host = Start(new PluginSettings { RivalsPerSide = 7 });

        Assert.Equal(3, host.Settings.RivalsPerSide);
        host.ChangeSettings(s => s.AheadColor = "nonsense");
        Assert.Equal("#3ddc84", host.Settings.AheadColor);
    }

    [Fact]
    public async Task A_port_change_moves_the_server()
    {
        var host = Start();
        var first = host.Port;

        host.ChangeSettings(s => s.Port = 9200);

        Assert.Equal(new[] { 8889, 9200 }, _portsAsked);
        Assert.NotEqual(first, host.Port);
        Assert.Equal("hidden", (string?)(await StateAsync())["phase"]);
        await Assert.ThrowsAsync<HttpRequestException>(() => _http.GetStringAsync($"http://127.0.0.1:{first}/state"));
    }

    [Fact]
    public void A_port_that_cannot_be_opened_shows_on_the_status_line_and_nothing_throws()
    {
        var host = Start(listen: _ => throw new HttpListenerException(5, "Access is denied"));

        Assert.StartsWith("The overlay page could not be served on port 8889: Access is denied. ", host.StatusLine);
        Assert.Equal(StatusTone.Problem, host.StatusTone);
        host.ShowTestTower = true;
        host.ShowTestTower = false;
        host.Push(new TelemetrySample { PacketUid = 1, GameMode = 7 });
    }

    [Fact]
    public async Task The_test_tower_takes_over_the_page_and_a_real_club_stage_turns_it_off()
    {
        var host = Start();
        var test = new List<bool>();
        host.TestTowerChanged += test.Add;

        host.ShowTestTower = true;

        await Eventually(async () => (string?)(await StateAsync())["source"] == "test");
        Assert.StartsWith("Showing the test tower. ", host.StatusLine);
        Assert.Equal(StatusTone.Live, host.StatusTone);

        // A shakedown is not a real stage.
        host.Push(new TelemetrySample { PacketUid = 1, SessionStartUid = 1, GameMode = 7, Shakedown = true });
        Assert.True(host.ShowTestTower);
        host.Push(new TelemetrySample { PacketUid = 2, SessionStartUid = 2, GameMode = 7, RouteId = 89, VehicleClassId = 21 });

        Assert.False(host.ShowTestTower);
        Assert.Equal(new[] { true, false }, test);
        Assert.Equal("live", (string?)(await StateAsync())["source"]);
        Assert.False(host.StatusLine.StartsWith("Showing the test tower.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Tower_on_hides_and_shows_the_test_tower_at_once()
    {
        var host = Start();
        host.ShowTestTower = true;
        await Eventually(async () => (string?)(await StateAsync())["phase"] != "hidden");

        host.ToggleTower();

        var off = await StateAsync();
        Assert.Equal("hidden", (string?)off["phase"]);
        Assert.Equal("test", (string?)off["source"]);
        Assert.StartsWith("The tower is switched off, test tower included. ", host.StatusLine);
        Assert.Equal(StatusTone.Idle, host.StatusTone);

        host.ToggleTower();

        Assert.NotEqual("hidden", (string?)(await StateAsync())["phase"]);
        Assert.StartsWith("Showing the test tower. ", host.StatusLine);
        Assert.Equal(StatusTone.Live, host.StatusTone);
    }

    [Fact]
    public void The_test_tower_is_never_saved_as_on()
    {
        var host = Start();
        host.ShowTestTower = true;
        host.ChangeSettings(s => s.SizePercent = 120);
        host.Dispose();

        lock (_saved)
            Assert.All(_saved, s => Assert.DoesNotContain("Test", Newtonsoft.Json.JsonConvert.SerializeObject(s)));
        Assert.NotEmpty(_saved);
    }

    [Fact]
    public async Task A_cookie_RaceNet_accepts_signs_in_and_names_the_account()
    {
        var host = Start();
        _signIn.Json(FakeHttp.Tokens("access-1"));
        _transport.Identity = """{"displayName":"Driver"}""";
        var lines = new List<string>();
        host.SignInLineChanged += lines.Add;

        var line = await SignIn(host, "refresh-1");

        Assert.Equal("Signed in as Driver.", line);
        Assert.Equal("Driver", host.AccountName);
        Assert.Equal(new[] { SignInText.Describe(SignInPhase.WaitingForWindow, null), "Signed in as Driver." }, lines);
        Assert.Equal("access-1", _transport.IdentityToken);
    }

    [Fact]
    public async Task A_game_change_keeps_the_sign_in_without_renewing_or_asking_for_the_name_again()
    {
        var first = Start();
        _signIn.Json(FakeHttp.Tokens("access-1"));
        _transport.Identity = """{"displayName":"Driver"}""";
        await SignIn(first, "refresh-1");
        var renewals = _signIn.Sent.Count;
        var lookups = _transport.IdentityLookups;
        var oldLines = new List<string>();
        first.SignInLineChanged += oldLines.Add;

        // SimHub rebuilds the plugin: the old host goes, a new one attaches to the same session.
        first.Dispose();
        var second = Start(new PluginSettings { Port = 0 });
        await Task.Delay(200);

        Assert.Equal(renewals, _signIn.Sent.Count);
        Assert.Equal(lookups, _transport.IdentityLookups);
        Assert.Equal(SignInPhase.SignedIn, second.SignIn.Phase);
        Assert.Equal("Signed in as Driver.", second.SignInLine);
        Assert.Equal("Driver", second.AccountName);

        await second.SignOutAsync();
        Assert.Empty(oldLines);
    }

    [Fact]
    public async Task Without_a_name_from_RaceNet_the_row_keeps_the_placeholder()
    {
        var host = Start();
        _signIn.Json(FakeHttp.Tokens("access-1"));

        var line = await SignIn(host, "refresh-1");

        Assert.Equal("Signed in. RaceNet gave no account name, so your row reads \"Driver\" until a board lists you.", line);
        Assert.Equal("Driver", host.AccountName);
    }

    [Fact]
    public async Task A_refused_cookie_stays_signed_out_and_a_later_failed_renewal_asks_to_sign_in_again()
    {
        var host = Start();
        _signIn.Status(HttpStatusCode.NoContent);

        Assert.Equal(SignInText.NotSignedIn, await SignIn(host, "refresh-1"));
        Assert.Equal(SignInPhase.SignedOut, host.SignIn.Phase);

        _signIn.Json(FakeHttp.Tokens("access-1"));
        await SignIn(host, "refresh-2");
        _signIn.Status(HttpStatusCode.NoContent);
        await _session.RenewAccessTokenAsync(default);
        await Eventually(() => Task.FromResult(host.SignInLine == "Sign in again: RaceNet did not accept the token."));
        Assert.Equal(SignInPhase.NeedsSignIn, host.SignIn.Phase);
    }

    [Fact]
    public async Task Clubs_come_from_RaceNet_through_the_signed_in_client()
    {
        var host = Start();
        _signIn.Json(FakeHttp.Tokens("access-1"));
        await SignIn(host, "refresh-1");

        var clubs = await host.LoadClubsAsync();

        Assert.True(clubs.IsSuccess);
        Assert.Contains(clubs.Value!, c => c.ClubId == "10002");
    }

    [Fact]
    public async Task RaceNet_answers_are_saved_while_the_setting_is_on()
    {
        var host = Start(new PluginSettings { SaveRaceNetData = true });
        _signIn.Json(FakeHttp.Tokens("access-1"));
        await SignIn(host, "refresh-1");

        await host.LoadClubsAsync();

        var session = Assert.Single(Directory.GetDirectories(_saves));
        var line = JObject.Parse(Assert.Single(File.ReadAllLines(Path.Combine(session, "requests.jsonl"))));
        Assert.StartsWith("wrc2023clubs/memberships/", (string?)line["path"]);
        Assert.Equal(_saves, host.SavesFolder);
    }

    [Fact]
    public async Task Nothing_is_saved_while_the_setting_is_off()
    {
        var host = Start();
        _signIn.Json(FakeHttp.Tokens("access-1"));
        await SignIn(host, "refresh-1");

        await host.LoadClubsAsync();

        Assert.False(Directory.Exists(_saves));
    }

    [Fact]
    public async Task A_Scandia_stage_pushed_through_the_host_reaches_the_page()
    {
        LiveFixtures.Apply(_transport.Fixtures, 1);
        var host = Start();
        _signIn.Json(FakeHttp.Tokens("access-1"));
        _transport.Identity = """{"displayName":"Driver"}""";
        await SignIn(host, "refresh-1");

        var samples = RecordingStages.From(
            RecordingReader.ReadFile(Path.Combine(Fixtures.RepoRoot, "fixtures", "rally-scandia-2026-10", "recording", "samples.csv.gz")), 1);
        foreach (var recorded in samples.TakeWhile(r => r.Sample.StageProgress < 0.1))
            host.Push(recorded.Sample);
        await host.Overlay.Tower.Pending;

        var state = await StateAsync();
        Assert.Equal("live", (string?)state["source"]);
        Assert.Equal("before-first-split", (string?)state["phase"]);
        Assert.StartsWith("SS1 ", (string?)state["stage"]!["label"]);
        Assert.StartsWith("Club 02", host.StatusLine);
        Assert.Contains("Rivals: ", host.StatusLine);

        host.ChangeSettings(s => s.SizePercent = 150);
        Assert.Equal(1.5, (double)(await StateAsync())["appearance"]!["scale"]!);
    }

    [Fact]
    public async Task The_rally_matched_is_saved_and_handed_back_after_a_restart()
    {
        LiveFixtures.Apply(_transport.Fixtures, 1);
        var host = Start();
        _signIn.Json(FakeHttp.Tokens("access-1"));
        await SignIn(host, "refresh-1");
        var samples = RecordingStages.From(
            RecordingReader.ReadFile(Path.Combine(Fixtures.RepoRoot, "fixtures", "rally-scandia-2026-10", "recording", "samples.csv.gz")), 1);
        foreach (var recorded in samples.TakeWhile(r => r.Sample.StageProgress < 0.1))
            host.Push(recorded.Sample);
        await host.Overlay.Tower.Pending;

        Assert.Equal(("10002", "eventScandia"), (host.Settings.LastClubId, host.Settings.LastRallyId));
        await Eventually(() => Task.FromResult(_saved.Count > 0));
        lock (_saved)
            Assert.Equal("eventScandia", _saved.Last().LastRallyId);

        host.Dispose();
        var restarted = Start(host.Settings);
        Assert.Equal(("10002", "eventScandia"), (restarted.Overlay.Identifier.PreviousRally?.ClubId, restarted.Overlay.Identifier.PreviousRally?.RallyId));
    }

    [Fact]
    public async Task Saving_now_waits_for_a_save_the_timer_has_under_way()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var saves = 0;
        _host = new OverlayHost(new PluginSettings(), _transport, _session, SystemClock.Instance,
            _ => new HttpListenerOverlayListener(0),
            _ =>
            {
                Interlocked.Increment(ref saves);
                entered.TrySetResult();
                release.Wait(Wait);
            },
            _ => { });
        _host.Start();
        _host.ToggleTower();
        await entered.Task.WaitAsync(Wait);

        var saveNow = Task.Run(_host.SaveChanges);
        await Task.Delay(200);
        Assert.False(saveNow.IsCompleted);

        release.Set();
        await saveNow.WaitAsync(Wait);
        Assert.Equal(1, saves);
    }

    /// <summary>The Scandia fixtures, plus an answer for the account name lookup.</summary>
    private sealed class Transport : IRaceNetTransport
    {
        public FixtureTransport Fixtures { get; } = new(Tests.Fixtures.RaceNetFolder);

        public string? Identity { get; set; }

        public string? IdentityToken { get; private set; }

        public int IdentityLookups { get; private set; }

        public Task<RaceNetResponse> GetAsync(string path, string accessToken, CancellationToken cancellationToken)
        {
            if (path != AccountName.Path)
                return Fixtures.GetAsync(path, accessToken, cancellationToken);
            IdentityToken = accessToken;
            IdentityLookups++;
            return Task.FromResult(Identity == null ? new RaceNetResponse(404, null) : new RaceNetResponse(200, Identity));
        }
    }
}
