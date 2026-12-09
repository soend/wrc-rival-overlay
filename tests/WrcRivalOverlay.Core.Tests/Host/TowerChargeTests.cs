using System.Net;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Web;

namespace WrcRivalOverlay.Core.Tests.Host;

/// <summary>
/// Which host runs the tower, with stand-ins for the app's signal, the port, the timers and the files. The sign-in
/// session outlives each <see cref="TowerCharge"/>, as the plugin's outlives each plugin object SimHub makes.
/// </summary>
public sealed class TowerChargeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wrc-tower-charge-" + Guid.NewGuid().ToString("N"));
    private readonly PluginPaths _paths;
    private readonly SharedSettingsFile _file;
    private readonly TokenStore _store;
    private readonly FakeHttp _signInHttp = new();
    private readonly RaceNetTokenProvider _tokens;
    private readonly FakeSignInBrowser _browser = new();
    private readonly SignInSession _session;
    private readonly AppSignal _app = new();
    private readonly Ports _ports = new();
    private readonly HandTimers _timers = new();
    private readonly List<string> _log = new();
    private readonly List<TowerCharge> _charges = new();
    private int _firstFills;

    public TowerChargeTests()
    {
        _paths = new PluginPaths(_folder);
        _file = new SharedSettingsFile(_paths.SettingsFile, Log);
        _store = new TokenStore(_paths.SignInFile, new TokenStoreTests.FakeProtector());
        _tokens = new RaceNetTokenProvider(new HttpClient(_signInHttp), SystemClock.Instance);
        _session = new SignInSession(_tokens, new NoRaceNet(), SystemClock.Instance, Log, _store, _browser);
    }

    public void Dispose()
    {
        foreach (var charge in _charges)
            charge.Dispose();
        _session.Dispose();
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    private void Log(string line)
    {
        lock (_log)
            _log.Add(line);
    }

    private TowerCharge Charge(bool plugin = true, PluginSettings? simHubs = null, RunStart? runStart = null)
    {
        var charge = new TowerCharge(plugin ? _app : null, _file, () =>
            {
                _firstFills++;
                return simHubs;
            }, _session, new NoRaceNet(), SystemClock.Instance, _ports.Listen, Log, startTimer: _timers.Start,
            runStart: runStart);
        _charges.Add(charge);
        return charge;
    }

    private async Task<TowerCharge> SignedInPluginCharge()
    {
        _store.Save("fake-refresh-1", DateTimeOffset.UtcNow);
        _signInHttp.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));
        var charge = Charge();
        await charge.StartAsync();
        await Eventually(() => _session.Phase == SignInPhase.SignedIn);
        return charge;
    }

    private Task Poll() => _timers.Tick(TowerCharge.PollInterval);

    /// <summary>Starts the app, lets its first wait for the web port run out, and returns once the start is done.</summary>
    private async Task StartPastTheWait(TowerCharge charge)
    {
        var start = charge.StartAsync();
        for (var i = 0; i < TowerCharge.PortWaitTries && !start.IsCompleted; i++)
            await _timers.Tick(TowerCharge.PortWaitInterval);
        await start;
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

    private JObject SavedSettings() => JObject.Parse(File.ReadAllText(_paths.SettingsFile));

    [Fact]
    public async Task The_plugin_takes_charge_when_the_app_is_not_running()
    {
        var charge = Charge();
        var changes = 0;
        charge.ChargeChanged += () => changes++;

        await charge.StartAsync();

        Assert.True(charge.InCharge);
        Assert.NotNull(charge.CurrentHost);
        Assert.Equal(PluginSettings.DefaultPort, Assert.Single(_ports.Open).Port);
        Assert.Equal(new[] { TowerCharge.PollInterval }, _timers.Running);
        Assert.Equal(1, changes);
        Assert.False(charge.WebPortTaken);
        Assert.True(charge.CanSignIn);
    }

    [Fact]
    public async Task The_plugin_stands_down_from_the_start_while_the_app_runs()
    {
        _store.Save("fake-refresh-1", DateTimeOffset.UtcNow);
        _app.Running = true;
        var charge = Charge();

        await charge.StartAsync();

        Assert.False(charge.InCharge);
        Assert.Null(charge.CurrentHost);
        Assert.Empty(_ports.Open);
        Assert.True(_session.IsSuspended);
        Assert.False(charge.CanSignIn);
        Assert.False(File.Exists(_paths.SettingsFile));
        Assert.Equal(0, _firstFills);
        Assert.Empty(_signInHttp.Sent);
    }

    [Fact]
    public async Task The_plugin_stands_down_and_takes_the_tower_back_twice_in_a_row()
    {
        var charge = Charge();
        await charge.StartAsync();
        var states = new List<bool>();
        charge.ChargeChanged += () => states.Add(charge.InCharge);

        for (var round = 0; round < 2; round++)
        {
            _app.Running = true;
            await Poll();
            Assert.False(charge.InCharge);
            Assert.Null(charge.CurrentHost);
            Assert.Empty(_ports.Open);

            await Poll();
            Assert.False(charge.InCharge);

            _app.Running = false;
            await Poll();
            Assert.True(charge.InCharge);
            Assert.NotNull(charge.CurrentHost);
            Assert.Single(_ports.Open);
            Assert.False(_session.IsSuspended);
        }

        Assert.Equal(new[] { false, true, false, true }, states);
        Assert.Equal(3, _ports.Opened);
    }

    [Fact]
    public async Task Standing_down_hands_over_in_order_and_closes_the_port_last()
    {
        var charge = await SignedInPluginCharge();
        _store.Delete();
        var steps = new List<string>();
        charge.StandingDown += () => steps.Add(
            $"standing down: suspended {_session.IsSuspended}, token saved {_store.Load().RefreshToken != null}, settings flushed {!(bool)SavedSettings()["TowerOn"]!}");
        _ports.Open.Single().Closed += () => steps.Add(
            $"port closed: settings flushed {!(bool)SavedSettings()["TowerOn"]!}");

        charge.ToggleTower();
        _app.Running = true;
        await Poll();

        Assert.Equal(new[]
        {
            "standing down: suspended True, token saved True, settings flushed False",
            "port closed: settings flushed True",
        }, steps);
        Assert.Equal("fake-refresh-2", _store.Load().RefreshToken);
    }

    [Fact]
    public async Task Settings_and_sign_in_changed_by_the_app_are_the_ones_used_after_the_take_back()
    {
        var charge = await SignedInPluginCharge();
        _app.Running = true;
        await Poll();

        // The app runs the tower meanwhile and saves its own changes.
        var appSaved = _file.Load();
        appSaved.TowerOn = false;
        appSaved.Port = 9100;
        _file.Save(appSaved);
        _store.Save("fake-refresh-from-app", DateTimeOffset.UtcNow);
        _signInHttp.Sent.Clear();
        _signInHttp.Json(FakeHttp.Tokens("access-2"));

        _app.Running = false;
        await Poll();
        await Eventually(() => _signInHttp.Sent.Count == 1 && _session.Phase == SignInPhase.SignedIn);

        Assert.False(charge.Settings.TowerOn);
        Assert.Equal(9100, charge.Settings.Port);
        Assert.Equal(9100, Assert.Single(_ports.Open).Port);
        Assert.Equal("RACENET-REFRESH-TOKEN=fake-refresh-from-app",
            string.Join(";", _signInHttp.Sent[0].Request.Headers.GetValues("Cookie")));
    }

    [Fact]
    public async Task A_sign_out_in_the_app_signs_the_plugin_out_on_the_take_back()
    {
        var charge = await SignedInPluginCharge();
        _app.Running = true;
        await Poll();
        _store.Delete();

        _app.Running = false;
        await Poll();
        await Eventually(() => _session.Phase == SignInPhase.SignedOut);

        Assert.False(_tokens.HasRefreshToken);
        Assert.Null(_session.AccountName);
        Assert.True(charge.CanSignIn);
    }

    [Fact]
    public async Task While_stood_down_nothing_changes_and_nothing_is_written()
    {
        var charge = Charge();
        await charge.StartAsync();
        _app.Running = true;
        await Poll();
        var before = File.ReadAllText(_paths.SettingsFile);
        var written = File.GetLastWriteTimeUtc(_paths.SettingsFile);

        charge.ChangeSettings(s => s.Port = 9200);
        charge.ToggleTower();
        charge.ResetAppearance();
        var signIn = await charge.SignInWithWindowAsync();
        var signOut = await charge.SignOutAsync();
        charge.Push(new Core.Telemetry.TelemetrySample());
        await Task.Delay(1500);

        Assert.Equal(before, File.ReadAllText(_paths.SettingsFile));
        Assert.Equal(written, File.GetLastWriteTimeUtc(_paths.SettingsFile));
        Assert.True(charge.Settings.TowerOn);
        Assert.Equal(PluginSettings.DefaultPort, charge.Settings.Port);
        Assert.False(_browser.Opened.Task.IsCompleted);
        Assert.Equal(_session.Line, signIn);
        Assert.Equal(_session.Line, signOut);
        Assert.False(charge.CanSignIn);
        Assert.False(charge.CanSignOut);
    }

    [Fact]
    public async Task The_shared_file_is_filled_from_SimHubs_settings_once()
    {
        var first = Charge(simHubs: new PluginSettings { Port = 9300, TowerOn = false });
        await first.StartAsync();
        first.Dispose();
        _file.Save(new PluginSettings { Port = 9400 });

        var second = Charge(simHubs: new PluginSettings { Port = 9300, TowerOn = false });
        await second.StartAsync();

        Assert.Equal(1, _firstFills);
        Assert.Equal(9400, second.Settings.Port);
        Assert.Equal(new[] { 9300, 9400 }, _ports.Asked);
    }

    [Fact]
    public async Task A_damaged_settings_file_runs_on_defaults_and_is_replaced_only_once_a_setting_changes()
    {
        Directory.CreateDirectory(_paths.DataFolder);
        File.WriteAllText(_paths.SettingsFile, "{damaged");
        var charge = Charge();

        await charge.StartAsync();
        await Task.Delay(1500);

        Assert.True(charge.InCharge);
        Assert.Equal(PluginSettings.DefaultPort, charge.Settings.Port);
        Assert.Equal("{damaged", File.ReadAllText(_paths.SettingsFile));
        Assert.Equal(0, _firstFills);
        Assert.Contains(_log, l => l.StartsWith("settings.json could not be read", StringComparison.Ordinal));

        charge.ToggleTower();
        _app.Running = true;
        await Poll();

        Assert.False((bool)SavedSettings()["TowerOn"]!);
    }

    [Fact]
    public async Task A_new_plugin_object_while_the_app_runs_keeps_the_sign_in_the_app_stored()
    {
        var old = await SignedInPluginCharge();
        _app.Running = true;
        await Poll();
        old.Dispose();
        _store.Save("fake-refresh-from-app", DateTimeOffset.UtcNow);

        var rebuilt = Charge();
        await rebuilt.StartAsync();

        Assert.False(rebuilt.InCharge);
        Assert.Equal("fake-refresh-from-app", _store.Load().RefreshToken);
    }

    private void Pin(string clubId)
    {
        var saved = _file.Load();
        saved.PinnedClubId = clubId;
        saved.PinnedClubName = "Club " + clubId;
        _file.Save(saved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_start_of_a_run_forgets_a_club_pinned_last_time(bool plugin)
    {
        Pin("10002");
        var charge = Charge(plugin, runStart: new RunStart());

        await charge.StartAsync();

        Assert.Null(charge.Settings.PinnedClubId);
        Assert.Null(charge.Settings.PinnedClubName);
        Assert.Null(_file.Load().PinnedClubId);
        Assert.Null(_file.Load().PinnedClubName);
    }

    [Fact]
    public async Task Without_a_run_start_the_pinned_club_stays()
    {
        Pin("10002");
        var charge = Charge(plugin: false);

        await charge.StartAsync();

        Assert.Equal("10002", charge.Settings.PinnedClubId);
        Assert.Equal("10002", _file.Load().PinnedClubId);
    }

    [Fact]
    public async Task A_new_plugin_object_in_the_same_run_of_SimHub_keeps_the_club_pinned_in_it()
    {
        Pin("10002");
        var simHub = new RunStart();
        var first = Charge(runStart: simHub);
        await first.StartAsync();
        first.Dispose();
        Assert.Null(_file.Load().PinnedClubId);

        // The Driver pins a club, then a game change makes SimHub build a new plugin object.
        Pin("10003");
        var second = Charge(runStart: simHub);
        await second.StartAsync();

        Assert.Equal("10003", second.Settings.PinnedClubId);
        Assert.Equal("10003", _file.Load().PinnedClubId);
    }

    [Fact]
    public async Task A_plugin_started_while_the_app_runs_keeps_the_club_pinned_in_the_app_on_the_take_back()
    {
        Pin("10002");
        _app.Running = true;
        var charge = Charge(runStart: new RunStart());
        await charge.StartAsync();
        Assert.Equal("10002", _file.Load().PinnedClubId);

        _app.Running = false;
        await Poll();

        Assert.True(charge.InCharge);
        Assert.Equal("10002", charge.Settings.PinnedClubId);
        Assert.Equal("10002", _file.Load().PinnedClubId);
    }

    [Fact]
    public async Task The_app_forgets_the_pinned_club_only_once_the_port_is_its_own()
    {
        Pin("10002");
        _ports.Taken.Add(PluginSettings.DefaultPort);
        var charge = Charge(plugin: false, runStart: new RunStart());

        await StartPastTheWait(charge);

        // Another program holds the port, so settings.json may still be that program's.
        Assert.True(charge.WebPortTaken);
        Assert.Equal("10002", _file.Load().PinnedClubId);

        _ports.Taken.Clear();
        await _timers.Tick(TowerCharge.PortRetryInterval);
        await Eventually(() => !charge.WebPortTaken);

        Assert.Null(charge.Settings.PinnedClubId);
        Assert.Null(_file.Load().PinnedClubId);
    }

    [Fact]
    public async Task The_app_waits_while_another_program_serves_on_the_port_and_starts_once_it_is_free()
    {
        _ports.Taken.Add(PluginSettings.DefaultPort);
        _store.Save("fake-refresh-1", DateTimeOffset.UtcNow);
        var charge = Charge(plugin: false);

        await StartPastTheWait(charge);

        Assert.True(charge.InCharge);
        Assert.True(charge.WebPortTaken);
        Assert.Equal(PluginSettings.DefaultPort, charge.WebPort);
        Assert.True(_session.IsSuspended);
        Assert.False(charge.CanSignIn);
        Assert.False(charge.CanSignOut);
        Assert.Empty(_ports.Open);
        Assert.Empty(_signInHttp.Sent);
        Assert.Contains(TowerCharge.PortRetryInterval, _timers.Running);
        Assert.Equal(PluginSettings.DefaultPort, charge.CurrentHost!.Port);

        await _timers.Tick(TowerCharge.PortRetryInterval);
        Assert.True(charge.WebPortTaken);
        Assert.Empty(_signInHttp.Sent);

        _ports.Taken.Clear();
        _signInHttp.Json(FakeHttp.Tokens("access-1"));
        await _timers.Tick(TowerCharge.PortRetryInterval);
        await Eventually(() => _session.Phase == SignInPhase.SignedIn);

        Assert.False(charge.WebPortTaken);
        Assert.False(_session.IsSuspended);
        Assert.Equal(PluginSettings.DefaultPort, Assert.Single(_ports.Open).Port);
        Assert.DoesNotContain(TowerCharge.PortRetryInterval, _timers.Running);
        Assert.True(charge.CanSignOut);
    }

    [Fact]
    public async Task A_port_that_frees_just_after_the_wait_is_taken_in_order_by_the_retry()
    {
        _ports.Taken.Add(PluginSettings.DefaultPort);
        // The plugin closes the port just after the app's last try in the wait.
        _ports.AfterAsk = _ =>
        {
            if (_ports.Asked.Count == 1 + TowerCharge.PortWaitTries)
                _ports.Taken.Clear();
        };
        var charge = Charge(plugin: false);

        await StartPastTheWait(charge);

        Assert.True(charge.WebPortTaken);
        Assert.True(_session.IsSuspended);
        Assert.Empty(_ports.Open);
        Assert.Equal(1 + TowerCharge.PortWaitTries, _ports.Asked.Count);

        await _timers.Tick(TowerCharge.PortRetryInterval);

        Assert.False(charge.WebPortTaken);
        Assert.False(_session.IsSuspended);
        Assert.Equal(PluginSettings.DefaultPort, Assert.Single(_ports.Open).Port);
        Assert.True(charge.CurrentHost!.IsServing);
    }

    [Fact]
    public async Task The_app_takes_over_from_a_plugin_that_stands_down_with_what_it_flushed()
    {
        var plugin = await SignedInPluginCharge();
        var appHttp = new FakeHttp();
        appHttp.Json(FakeHttp.Tokens("access-app", "fake-refresh-app"));
        using var appSession = new SignInSession(new RaceNetTokenProvider(new HttpClient(appHttp), SystemClock.Instance),
            new NoRaceNet(), SystemClock.Instance, Log, _store, new FakeSignInBrowser());
        var app = new TowerCharge(null, _file, () => null, appSession, new NoRaceNet(), SystemClock.Instance, _ports.Listen,
            Log, startTimer: _timers.Start);
        _charges.Add(app);
        var changes = new List<(bool InCharge, bool Taken)>();
        app.ChargeChanged += () => changes.Add((app.InCharge, app.WebPortTaken));

        // The app reads settings.json and finds the plugin on the port, which then changes settings it has not saved.
        _app.Running = true;
        var start = app.StartAsync();
        await Eventually(() => _timers.Running.Contains(TowerCharge.PortWaitInterval));
        plugin.ChangeSettings(s =>
        {
            s.TowerOn = false;
            s.LastClubId = "1002";
            s.LastRallyId = "2017";
        });
        await _timers.Tick(TowerCharge.PortWaitInterval);

        Assert.True(app.Starting);
        Assert.False(app.WebPortTaken);
        Assert.False(app.InCharge);
        Assert.False(app.CanSignIn);
        Assert.Empty(changes);

        // The plugin stands down: it saves the token and the settings, and closes the port last.
        await Poll();
        Assert.Empty(_ports.Open);
        await _timers.Tick(TowerCharge.PortWaitInterval);
        await start;
        await Eventually(() => appSession.Phase == SignInPhase.SignedIn);

        Assert.Equal(new[] { (true, false) }, changes);
        Assert.False(app.Starting);
        Assert.False(app.Settings.TowerOn);
        Assert.Equal("2017", app.Settings.LastRallyId);
        Assert.Equal("2017", app.CurrentHost!.Overlay.Identifier.PreviousRally!.RallyId);
        Assert.Equal(PluginSettings.DefaultPort, Assert.Single(_ports.Open).Port);
        Assert.DoesNotContain(TowerCharge.PortWaitInterval, _timers.Running);
        Assert.Equal("RACENET-REFRESH-TOKEN=fake-refresh-2",
            string.Join(";", appHttp.Sent[0].Request.Headers.GetValues("Cookie")));
    }

    [Fact]
    public async Task The_app_says_the_port_is_taken_only_once_the_wait_runs_out()
    {
        _ports.Taken.Add(PluginSettings.DefaultPort);
        var charge = Charge(plugin: false);
        var start = charge.StartAsync();
        await Eventually(() => _timers.Running.Contains(TowerCharge.PortWaitInterval));

        for (var i = 1; i < TowerCharge.PortWaitTries; i++)
        {
            await _timers.Tick(TowerCharge.PortWaitInterval);
            Assert.False(charge.WebPortTaken);
            Assert.True(charge.Starting);
        }
        Assert.False(start.IsCompleted);

        await _timers.Tick(TowerCharge.PortWaitInterval);
        await start;

        Assert.True(charge.WebPortTaken);
        Assert.False(charge.Starting);
        Assert.DoesNotContain(TowerCharge.PortWaitInterval, _timers.Running);
        Assert.Contains(TowerCharge.PortRetryInterval, _timers.Running);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_exit_during_the_wait_ends_it_at_once_and_leaves_nothing_open(bool dispose)
    {
        _store.Save("fake-refresh-1", DateTimeOffset.UtcNow);
        _ports.Taken.Add(PluginSettings.DefaultPort);
        var charge = Charge(plugin: false);
        var start = charge.StartAsync();
        await Eventually(() => _timers.Running.Contains(TowerCharge.PortWaitInterval));
        await _timers.Tick(TowerCharge.PortWaitInterval);

        if (dispose)
            charge.Dispose();
        else
            await charge.StopAsync();
        await start;

        Assert.False(charge.InCharge);
        Assert.Null(charge.CurrentHost);
        Assert.Empty(_ports.Open);
        Assert.Empty(_timers.Running);
        Assert.Empty(_signInHttp.Sent);
        Assert.False(_session.IsSuspended);
        Assert.False(charge.Starting);
    }

    [Fact]
    public async Task While_another_program_holds_the_port_only_a_new_port_is_taken_and_only_the_port_is_written()
    {
        _ports.Taken.Add(PluginSettings.DefaultPort);
        _ports.Taken.Add(9100);
        var charge = Charge(plugin: false);
        await StartPastTheWait(charge);
        // Meanwhile the program on the port, a plugin, saves a setting of its own.
        _file.Save(new PluginSettings { HighlightColor = "#123456" });

        charge.ToggleTower();
        charge.ChangeSettings(s => s.SizePercent = 150);
        charge.ResetAppearance();
        Assert.True(charge.Settings.TowerOn);
        Assert.Equal(100, charge.Settings.SizePercent);

        charge.ChangeSettings(s =>
        {
            s.Port = 9100;
            s.SizePercent = 150;
        });
        await Eventually(() => charge.WebPort == 9100);
        await Eventually(() => (int)SavedSettings()["Port"]! == 9100);

        Assert.True(charge.WebPortTaken);
        Assert.Equal(9100, charge.Settings.Port);
        Assert.Equal(100, charge.Settings.SizePercent);
        Assert.Equal("#123456", (string)SavedSettings()["HighlightColor"]!);
        Assert.Equal(100, (int)SavedSettings()["SizePercent"]!);
        Assert.True((bool)SavedSettings()["TowerOn"]!);
    }

    [Fact]
    public async Task Once_the_port_frees_the_app_reads_the_settings_again_and_keeps_a_port_chosen_meanwhile()
    {
        _ports.Taken.Add(PluginSettings.DefaultPort);
        _ports.Taken.Add(9100);
        var charge = Charge(plugin: false);
        await StartPastTheWait(charge);
        charge.ChangeSettings(s => s.Port = 9100);
        await Eventually(() => charge.WebPort == 9100);
        // The program on the port, a slow plugin, saves its settings with its own port before it lets go.
        _file.Save(new PluginSettings { TowerOn = false, LastClubId = "1002", LastRallyId = "2017" });
        var oldHost = charge.CurrentHost;

        _ports.Taken.Clear();
        await _timers.Tick(TowerCharge.PortRetryInterval);

        Assert.False(charge.WebPortTaken);
        Assert.NotSame(oldHost, charge.CurrentHost);
        Assert.Equal(9100, Assert.Single(_ports.Open).Port);
        Assert.Equal(9100, charge.Settings.Port);
        Assert.False(charge.Settings.TowerOn);
        Assert.Equal("2017", charge.CurrentHost!.Overlay.Identifier.PreviousRally!.RallyId);
        Assert.Equal(9100, (int)SavedSettings()["Port"]!);
        Assert.False((bool)SavedSettings()["TowerOn"]!);
    }

    [Fact]
    public async Task Once_the_port_frees_the_app_takes_the_settings_the_other_program_saved_with_their_port()
    {
        _ports.Taken.Add(PluginSettings.DefaultPort);
        var charge = Charge(plugin: false);
        await StartPastTheWait(charge);
        _file.Save(new PluginSettings { TowerOn = false });

        _ports.Taken.Clear();
        await _timers.Tick(TowerCharge.PortRetryInterval);

        Assert.False(charge.WebPortTaken);
        Assert.False(charge.Settings.TowerOn);
        Assert.Equal(PluginSettings.DefaultPort, Assert.Single(_ports.Open).Port);
    }

    [Fact]
    public async Task A_StandingDown_handler_that_throws_still_lets_the_port_close()
    {
        var charge = Charge();
        await charge.StartAsync();
        charge.StandingDown += () => throw new InvalidOperationException("A window failed to close.");
        var later = false;
        charge.StandingDown += () => later = true;
        charge.ToggleTower();

        _app.Running = true;
        await Poll();

        Assert.Empty(_ports.Open);
        Assert.Null(charge.CurrentHost);
        Assert.True(later);
        Assert.False((bool)SavedSettings()["TowerOn"]!);
        Assert.Contains(_log, l => l.Contains("A window failed to close.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Changing_the_port_while_waiting_tries_the_new_one_at_once()
    {
        _ports.Taken.Add(PluginSettings.DefaultPort);
        var charge = Charge(plugin: false);
        await StartPastTheWait(charge);

        charge.ChangeSettings(s => s.Port = 9100);
        await Eventually(() => !charge.WebPortTaken);

        Assert.Equal(9100, Assert.Single(_ports.Open).Port);
        Assert.False(_session.IsSuspended);
        await Eventually(() => charge.CanSignIn);
        await Eventually(() => File.Exists(_paths.SettingsFile) && (int)SavedSettings()["Port"]! == 9100);
    }

    [Fact]
    public async Task Changing_to_a_taken_port_while_running_waits_for_it()
    {
        var charge = Charge(plugin: false);
        await charge.StartAsync();
        Assert.False(charge.WebPortTaken);
        _ports.Taken.Add(9100);

        charge.ChangeSettings(s => s.Port = 9100);
        await Eventually(() => charge.WebPortTaken && _session.IsSuspended);

        Assert.Equal(9100, charge.WebPort);
        Assert.Empty(_ports.Open);
        Assert.False(charge.CanSignIn);

        _ports.Taken.Clear();
        await _timers.Tick(TowerCharge.PortRetryInterval);

        Assert.False(charge.WebPortTaken);
        Assert.Equal(9100, Assert.Single(_ports.Open).Port);
    }

    [Fact]
    public async Task A_dispose_while_the_retry_resumes_the_sign_in_serves_nothing_and_says_nothing()
    {
        _store.Save("fake-refresh-1", DateTimeOffset.UtcNow);
        _signInHttp.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));
        var charge = Charge(plugin: false);
        await charge.StartAsync();
        await Eventually(() => _session.Phase == SignInPhase.SignedIn);
        _ports.Taken.Add(9100);
        charge.ChangeSettings(s => s.Port = 9100);
        await Eventually(() => charge.WebPortTaken && _session.IsSuspended);
        // The other host signed out, so the resume says so, and the window closes the app right then.
        _store.Delete();
        _session.LineChanged += _ => charge.Dispose();
        var changesAfter = 0;
        charge.ChargeChanged += () => changesAfter++;
        _ports.Taken.Clear();

        await _timers.Tick(TowerCharge.PortRetryInterval);

        Assert.Equal(0, changesAfter);
        Assert.Empty(_ports.Open);
        Assert.DoesNotContain(_log, l => l == "Port 9100 is free now.");
    }

    [Fact]
    public async Task The_app_on_exit_saves_everything_and_closes_the_port()
    {
        _store.Save("fake-refresh-1", DateTimeOffset.UtcNow);
        _signInHttp.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));
        var charge = Charge(plugin: false);
        await charge.StartAsync();
        await Eventually(() => _session.Phase == SignInPhase.SignedIn);
        _store.Delete();
        charge.ToggleTower();

        await charge.StopAsync();

        Assert.Empty(_ports.Open);
        Assert.True(_session.IsSuspended);
        Assert.Equal("fake-refresh-2", _store.Load().RefreshToken);
        Assert.False((bool)SavedSettings()["TowerOn"]!);
        Assert.Empty(_timers.Running);
    }

    [Fact]
    public async Task It_says_it_stood_down_only_after_standing_down_and_not_before_the_first_decision()
    {
        _app.Running = true;
        var charge = Charge();
        var seen = new List<bool>();
        charge.ChargeChanged += () => seen.Add(charge.StoodDown);

        Assert.False(charge.StoodDown);
        await charge.StartAsync();
        Assert.True(charge.StoodDown);

        _app.Running = false;
        await Poll();
        Assert.False(charge.StoodDown);

        _app.Running = true;
        await Poll();
        Assert.True(charge.StoodDown);
        Assert.Equal(new[] { true, false, true }, seen);
    }

    [Fact]
    public async Task The_browser_source_address_follows_the_saved_port_while_stood_down()
    {
        _file.Save(new PluginSettings { Port = 9124 });
        _app.Running = true;
        var charge = Charge();

        await charge.StartAsync();
        Assert.Equal("http://127.0.0.1:9124/", charge.BrowserSourceAddress);

        _app.Running = false;
        await Poll();
        Assert.Equal(charge.CurrentHost!.BrowserSourceAddress, charge.BrowserSourceAddress);
        Assert.Equal("http://127.0.0.1:9124/", charge.BrowserSourceAddress);
    }

    [Fact]
    public void The_signal_names_never_change_so_a_plugin_and_an_app_of_other_versions_find_each_other()
    {
        Assert.Equal(@"Local\WrcRivalOverlay.AppRunning", AppSignals.RunningName);
        Assert.Equal(@"Local\WrcRivalOverlay.AppWake", AppSignals.WakeName);
    }

    [Fact]
    public void The_stand_down_texts_are_the_specs()
    {
        Assert.Equal("The WRC rival tower app is running and serves the tower. Change settings and sign in there. "
                     + "Close the app to hand the tower back to SimHub.", TowerCharge.StandDownNotice);
        Assert.Equal("The WRC rival tower app serves the tower.", TowerCharge.StandDownStatusLine);
    }

    private sealed class AppSignal : IAppSignal
    {
        public volatile bool Running;

        public bool AppIsRunning() => Running;
    }

    /// <summary>Timers that tick only when a test says so.</summary>
    private sealed class HandTimers
    {
        private readonly List<(TimeSpan Interval, Func<Task> Tick, Handle Handle)> _timers = new();

        public IReadOnlyList<TimeSpan> Running
        {
            get
            {
                lock (_timers)
                    return _timers.Where(t => !t.Handle.Disposed).Select(t => t.Interval).ToList();
            }
        }

        public IDisposable Start(TimeSpan interval, Func<Task> tick)
        {
            var handle = new Handle();
            lock (_timers)
                _timers.Add((interval, tick, handle));
            return handle;
        }

        /// <summary>Ticks every running timer of this interval once and waits for the ticks to finish.</summary>
        public Task Tick(TimeSpan interval)
        {
            List<Func<Task>> ticks;
            lock (_timers)
                ticks = _timers.Where(t => t.Interval == interval && !t.Handle.Disposed).Select(t => t.Tick).ToList();
            return Task.WhenAll(ticks.Select(t => t()));
        }

        private sealed class Handle : IDisposable
        {
            public volatile bool Disposed;

            public void Dispose() => Disposed = true;
        }
    }

    /// <summary>Ports that open as stand-in listeners, or throw as a port another program holds does.</summary>
    private sealed class Ports
    {
        private readonly List<FakeListener> _open = new();

        public HashSet<int> Taken { get; } = new();

        public List<int> Asked { get; } = new();

        public int Opened { get; private set; }

        /// <summary>Runs after each ask, as another program closing or opening a port meanwhile.</summary>
        public Action<int>? AfterAsk { get; set; }

        public IReadOnlyList<FakeListener> Open
        {
            get
            {
                lock (_open)
                    return _open.Where(l => !l.IsClosed).ToList();
            }
        }

        public IOverlayListener Listen(int port)
        {
            try
            {
                lock (_open)
                {
                    Asked.Add(port);
                    if (Taken.Contains(port) || _open.Any(l => !l.IsClosed && l.Port == port))
                        throw new HttpListenerException(183, "Another program uses the port.");
                    var listener = new FakeListener(port);
                    _open.Add(listener);
                    Opened++;
                    return listener;
                }
            }
            finally
            {
                AfterAsk?.Invoke(port);
            }
        }
    }

    private sealed class FakeListener : IOverlayListener
    {
        private readonly TaskCompletionSource<IOverlayExchange> _never = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FakeListener(int port) => Port = port;

        public event Action? Closed;

        public int Port { get; }

        public bool IsClosed { get; private set; }

        public Task<IOverlayExchange> AcceptAsync() => _never.Task;

        public void Dispose()
        {
            if (IsClosed)
                return;
            IsClosed = true;
            Closed?.Invoke();
            _never.TrySetException(new ObjectDisposedException(nameof(FakeListener)));
        }
    }

    /// <summary>RaceNet for the account name lookup. Nothing else is asked, since no stage runs.</summary>
    private sealed class NoRaceNet : IRaceNetTransport
    {
        public Task<RaceNetResponse> GetAsync(string path, string accessToken, CancellationToken cancellationToken) =>
            Task.FromResult(new RaceNetResponse(200, "{\"displayName\":\"Player 17\"}"));
    }
}
