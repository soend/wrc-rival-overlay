using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Tests.Host;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Web;

namespace WrcRivalOverlay.Core.Tests.App;

/// <summary>
/// The app without its windows, with stand-ins for the web and telemetry ports, the timers, the game's process,
/// SimHub's folder and the notifications. The files are real, in a temporary folder.
/// </summary>
public sealed class AppRunnerTests : IAsyncLifetime, IDisposable
{
    private static readonly string FixtureFolder =
        Path.Combine(Fixtures.RepoRoot, "tests", "WrcRivalOverlay.Core.Tests", "App", "GameConfig");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "wrc-app-runner-" + Guid.NewGuid().ToString("N"));
    private readonly PluginPaths _paths;
    private readonly string _telemetryFolder;
    private readonly FakeHttp _signInHttp = new();
    private readonly FakeHttp _github = new();
    private readonly FakeSignInBrowser _browser = new();
    private readonly AppNotificationsTests.FakeNotifier _notifier = new();
    private readonly GameProcess _game = new();
    private readonly WebPorts _web = new();
    private readonly UdpPorts _udp = new();
    private readonly HandTimers _timers = new();
    private readonly TestClock _clock = new();
    private readonly List<string> _log = new();
    private readonly List<AppRunner> _runners = new();
    private string? _simHubFolder;
    private int _simHubLookups;

    public AppRunnerTests()
    {
        _paths = new PluginPaths(Path.Combine(_root, "LocalAppData"));
        _telemetryFolder = Path.Combine(_root, "Documents", "My Games", "WRC", "telemetry");
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public void Dispose()
    {
        _signInHttp.Dispose();
        _github.Dispose();
    }

    public async Task DisposeAsync()
    {
        foreach (var runner in _runners)
            await runner.StopAsync();
        // No log line may ever carry a token.
        lock (_log)
            Assert.All(_log, line => Assert.DoesNotContain("fake-refresh", line));
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    private void Log(string line)
    {
        lock (_log)
            _log.Add(line);
    }

    private List<string> LogLines()
    {
        lock (_log)
            return _log.ToList();
    }

    private AppRunner Runner(string? release = null)
    {
        var tokens = new RaceNetTokenProvider(new HttpClient(_signInHttp), SystemClock.Instance);
        var parts = new AppRunnerParts(_paths, new NoRaceNet(), tokens, new TokenStoreTests.FakeProtector(),
            new Folders(_telemetryFolder), _game, new Finder(this), _notifier, Log)
        {
            SignInBrowser = _browser,
            VersionLine = "v1.3.0 (test)",
            ReleaseVersion = release,
            UpdateHttp = new HttpClient(_github),
            Clock = _clock,
            LocalNow = () => new DateTime(2026, 12, 8, 18, 0, 0, DateTimeKind.Local),
            Listen = _web.Listen,
            OpenTelemetry = _udp.Open,
            StartTimer = _timers.Start,
        };
        var runner = new AppRunner(parts);
        _runners.Add(runner);
        return runner;
    }

    private async Task<AppRunner> Started(string? release = null)
    {
        var runner = Runner(release);
        await runner.StartAsync();
        return runner;
    }

    /// <summary>Starts the app and lets its first wait for the web port run out.</summary>
    private async Task<AppRunner> StartedPastTheWait()
    {
        var runner = Runner();
        var start = runner.StartAsync();
        for (var i = 0; i < TowerCharge.PortWaitTries; i++)
        {
            await Eventually(() => start.IsCompleted || _timers.Running.Contains(TowerCharge.PortWaitInterval));
            await _timers.Tick(TowerCharge.PortWaitInterval);
        }
        await start;
        return runner;
    }

    private void UseConfig(string fixture, bool withStructure = true)
    {
        Directory.CreateDirectory(_telemetryFolder);
        File.Copy(Path.Combine(FixtureFolder, fixture), ConfigPath, overwrite: true);
        if (!withStructure)
            return;
        Directory.CreateDirectory(Path.Combine(_telemetryFolder, "udp"));
        File.WriteAllBytes(Path.Combine(_telemetryFolder, "udp", "rivaltower.json"), Encoding.UTF8.GetBytes(TelemetryStructure.RenderFile()));
    }

    private string ConfigPath => Path.Combine(_telemetryFolder, "config.json");

    private void WriteGameLog(DateTime utc)
    {
        Directory.CreateDirectory(_telemetryFolder);
        var path = Path.Combine(_telemetryFolder, "log.txt");
        File.WriteAllText(path, "Loaded Telemetry Config.");
        File.SetLastWriteTimeUtc(path, utc);
    }

    private Task GameCheck() => _timers.Tick(AppRunner.GameCheckInterval);

    private Task QuietCheck() => _timers.Tick(AppRunner.QuietCheckInterval);

    private static byte[] Update(ulong uid) =>
    [
        .. Encoding.ASCII.GetBytes("sesu"),
        .. BitConverter.GetBytes(uid),
        0x00, 0x00, 0x59, 0x00, 0x15, 0x00,
        0x00, 0x00, 0x48, 0x41, 0x00, 0x00, 0x80, 0x3e, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00,
    ];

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

    private void WriteSimHubSettings(string json)
    {
        _simHubFolder = Path.Combine(_root, "SimHub");
        var common = Path.Combine(_simHubFolder, "PluginsData", "Common");
        Directory.CreateDirectory(common);
        File.WriteAllText(Path.Combine(common, "RivalTowerPlugin.Settings.json"), json);
    }

    // ---- Starting

    [Fact]
    public async Task The_first_start_fills_the_shared_settings_from_what_SimHub_saved_for_the_plugin()
    {
        WriteSimHubSettings("{\"RivalsPerSide\":3,\"Port\":8890}");

        var runner = await Started();

        Assert.Equal(1, _simHubLookups);
        Assert.Equal(3, (int)JObject.Parse(File.ReadAllText(_paths.SettingsFile))["RivalsPerSide"]!);
        Assert.Equal(3, runner.Status.Settings.RivalsPerSide);
        Assert.Equal("http://127.0.0.1:8890/", runner.Status.BrowserSourceAddress);
        Assert.Contains(8890, _web.OpenPorts);
    }

    [Fact]
    public async Task Without_SimHub_the_first_start_uses_the_defaults()
    {
        var runner = await Started();

        Assert.Equal(1, _simHubLookups);
        Assert.True(File.Exists(_paths.SettingsFile));
        Assert.Equal(2, runner.Status.Settings.RivalsPerSide);
        Assert.Equal("http://127.0.0.1:8889/", runner.Status.BrowserSourceAddress);
    }

    [Fact]
    public async Task Once_the_shared_settings_exist_SimHub_is_not_looked_for()
    {
        WriteSimHubSettings("{\"RivalsPerSide\":3}");
        Directory.CreateDirectory(_paths.DataFolder);
        File.WriteAllText(_paths.SettingsFile, "{\"RivalsPerSide\":1}");

        var runner = await Started();

        Assert.Equal(0, _simHubLookups);
        Assert.Equal(1, runner.Status.Settings.RivalsPerSide);
    }

    [Fact]
    public async Task At_start_a_stored_sign_in_is_checked_with_RaceNet()
    {
        new TokenStore(_paths.SignInFile, new TokenStoreTests.FakeProtector()).Save("fake-refresh-1", DateTimeOffset.UtcNow);
        _signInHttp.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));

        var runner = await Started();
        await Eventually(() => runner.Status.RaceNet.Text == "Signed in as Player 17");

        Assert.Equal(ReadyMark.Fine, runner.Status.RaceNet.Mark);
        Assert.True(runner.Status.CanSignOut);
        Assert.Contains("Starting, version v1.3.0 (test).", LogLines());
    }

    [Fact]
    public async Task Before_anything_else_the_row_asks_for_a_sign_in()
    {
        UseConfig("app-in-place.json");

        var runner = await Started();
        await Eventually(() => runner.Status.Row.Headline == "Not signed in");

        Assert.Equal(StatusButton.SignIn, runner.Status.Row.Button);
        Assert.True(runner.Status.CanSignIn);
    }

    [Fact]
    public async Task The_local_test_preview_has_an_address_of_its_own()
    {
        var runner = await Started();

        Assert.NotNull(runner.Status.TestPreviewAddress);
        Assert.NotEqual(runner.Status.BrowserSourceAddress, runner.Status.TestPreviewAddress);
        Assert.Contains(0, _web.Asked);
    }

    [Fact]
    public async Task The_local_test_preview_shows_the_step_the_Driver_chooses_and_the_status_says_which()
    {
        var runner = await Started();
        Assert.Equal(TestTowerPreview.FullTowerStep, runner.Status.TestPreviewStep);
        var changes = 0;
        runner.StatusChanged += () => changes++;

        runner.ShowPreviewStep(TestTowerPreview.StandingsStep);

        Assert.Equal(TestTowerPreview.StandingsStep, runner.Status.TestPreviewStep);
        Assert.True(changes > 0);
    }

    [Fact]
    public async Task A_new_Standings_rows_puts_the_local_test_preview_on_the_standings()
    {
        var runner = await Started();

        runner.ChangeSettings(s => s.StandingsRows = 5);

        await Eventually(() => runner.Status.TestPreviewStep == TestTowerPreview.StandingsStep);
    }

    // ---- The web port

    [Fact]
    public async Task While_another_program_serves_on_the_web_port_the_row_says_so_and_sign_in_waits()
    {
        _web.Taken.Add(PluginSettings.DefaultPort);

        var runner = await StartedPastTheWait();

        Assert.Equal("Another program is serving on port 8889", runner.Status.Row.Headline);
        Assert.False(runner.Status.CanSignIn);
        Assert.False(runner.Status.CanSignOut);

        _web.Taken.Clear();
        await _timers.Tick(TowerCharge.PortRetryInterval);

        Assert.NotEqual("Another program is serving on port 8889", runner.Status.Row.Headline);
    }

    [Fact]
    public async Task While_the_app_waits_a_few_seconds_for_the_web_port_the_row_says_it_checks_the_sign_in()
    {
        _web.Taken.Add(PluginSettings.DefaultPort);
        var runner = Runner();

        var start = runner.StartAsync();
        await Eventually(() => _timers.Running.Contains(TowerCharge.PortWaitInterval));
        await _timers.Tick(TowerCharge.PortWaitInterval);

        Assert.Equal("Checking RaceNet sign-in", runner.Status.Row.Headline);
        Assert.Equal("Checking the sign-in", runner.Status.RaceNet.Text);
        Assert.False(runner.Status.CanSignIn);
        Assert.False(start.IsCompleted);
    }

    [Fact]
    public async Task An_exit_while_the_app_waits_for_the_web_port_does_not_wait_for_it()
    {
        _web.Taken.Add(PluginSettings.DefaultPort);
        var runner = Runner();
        var start = runner.StartAsync();
        await Eventually(() => _timers.Running.Contains(TowerCharge.PortWaitInterval));

        await runner.StopAsync();
        await start;

        Assert.Empty(_timers.Running);
        Assert.Contains("Stopped.", LogLines());
    }

    // ---- Telemetry

    [Fact]
    public async Task Entries_in_place_open_their_port_and_the_ready_check_shows_it()
    {
        UseConfig("app-in-place.json");

        var runner = await Started();

        Assert.Equal(new[] { 20888 }, _udp.OpenPorts);
        Assert.Equal(("Switched on, port 20888", ReadyMark.Fine), (runner.Status.Telemetry.Text, runner.Status.Telemetry.Mark));
        Assert.Equal(20888, runner.Status.TelemetryPort);
    }

    [Fact]
    public async Task Switching_telemetry_on_writes_the_entries_opens_the_port_and_notes_the_change()
    {
        UseConfig("simhub.json", withStructure: false);
        var runner = await Started();
        Assert.Equal(GameTelemetryState.NotSwitchedOn, runner.State().Telemetry);
        Assert.Empty(_udp.OpenPorts);

        await runner.SwitchTelemetryOn();

        Assert.Equal(GameTelemetryState.InPlace, runner.State().Telemetry);
        Assert.Equal(new[] { 20888 }, _udp.OpenPorts);
        Assert.Contains("\"port\": 20888", File.ReadAllText(ConfigPath), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_telemetryFolder, "config.rivaltower-backup.json")));
        await Eventually(() => File.Exists(_paths.AppSettingsFile)
                               && new AppSettingsFile(_paths.AppSettingsFile, _ => { }).Load().LastConfigChangeUtc == _clock.UtcNow.UtcDateTime);
    }

    [Fact]
    public async Task A_change_while_the_game_runs_asks_for_a_restart_until_a_packet_comes()
    {
        UseConfig("simhub.json", withStructure: false);
        _game.Running = true;
        WriteGameLog(_clock.UtcNow.UtcDateTime.AddMinutes(-10));
        var runner = await Started();

        await runner.SwitchTelemetryOn();
        Assert.True(runner.State().RestartNeeded);
        await GameCheck();
        Assert.True(runner.State().RestartNeeded);

        var changes = 0;
        runner.StatusChanged += () => Interlocked.Increment(ref changes);
        _udp.Send(20888, Update(1));

        Assert.False(runner.State().RestartNeeded);
        Assert.True(runner.State().ReceivingPackets);
        Assert.True(changes > 0);
        await GameCheck();
        Assert.False(runner.State().RestartNeeded);
    }

    [Fact]
    public async Task A_port_the_app_cannot_open_shows_as_taken_and_moving_picks_the_next_free_one()
    {
        UseConfig("app-in-place.json");
        _udp.Taken.Add(20888);
        var runner = await Started();

        Assert.True(runner.State().TelemetryPortBlocked);
        Assert.Equal("Port 20888 is used by another program", runner.Status.Telemetry.Text);

        await runner.MoveTelemetryToFreePort();

        Assert.Equal(new[] { 20889 }, _udp.OpenPorts);
        Assert.False(runner.State().TelemetryPortBlocked);
        Assert.Equal("Switched on, port 20889", runner.Status.Telemetry.Text);
        Assert.Contains("\"port\": 20889", File.ReadAllText(ConfigPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_port_that_frees_later_is_opened_on_the_game_check()
    {
        UseConfig("app-in-place.json");
        _udp.Taken.Add(20888);
        var runner = await Started();

        _udp.Taken.Clear();
        await GameCheck();

        Assert.Equal(new[] { 20888 }, _udp.OpenPorts);
        Assert.False(runner.State().TelemetryPortBlocked);
    }

    [Fact]
    public async Task Removing_telemetry_closes_the_port_and_the_button_comes_back()
    {
        UseConfig("app-in-place.json");
        var runner = await Started();

        await runner.RemoveTelemetry();

        Assert.Empty(_udp.OpenPorts);
        Assert.Equal(GameTelemetryState.NotSwitchedOn, runner.State().Telemetry);
        Assert.False(File.Exists(Path.Combine(_telemetryFolder, "udp", "rivaltower.json")));
    }

    [Fact]
    public async Task A_failed_remove_says_so_on_the_telemetry_line()
    {
        UseConfig("app-in-place.json");
        var runner = await Started();
        File.SetAttributes(ConfigPath, FileAttributes.ReadOnly);
        try
        {
            await runner.RemoveTelemetry();
        }
        finally
        {
            File.SetAttributes(ConfigPath, FileAttributes.Normal);
        }

        var status = AppStatus.Of(SignedIn(runner.State()));
        Assert.Equal("The app could not change the game's config. See the log.", status.ConfigWriteProblem);
        Assert.True(status.CanRemoveTelemetry);
        Assert.Contains(LogLines(), l => l.StartsWith("Telemetry: removing telemetry from the game's config failed: ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_failed_write_says_so_on_the_row_and_in_the_log()
    {
        UseConfig("simhub.json", withStructure: false);
        var runner = await Started();
        File.SetAttributes(ConfigPath, FileAttributes.ReadOnly);
        try
        {
            await runner.SwitchTelemetryOn();
        }
        finally
        {
            File.SetAttributes(ConfigPath, FileAttributes.Normal);
        }

        Assert.True(runner.State().ConfigWriteFailed);
        Assert.Equal("The app could not change the game's config. See the log.", AppStatus.Of(SignedIn(runner.State())).Row.SecondLine);
        Assert.Contains(LogLines(), l => l.StartsWith("Telemetry: switching telemetry on failed: ", StringComparison.Ordinal));

        // Fixed by hand: the failure no longer shows once the entries change.
        UseConfig("app-in-place.json");
        await runner.SwitchTelemetryOn();
        Assert.False(runner.State().ConfigWriteFailed);
    }

    private static AppState SignedIn(AppState state)
    {
        state.SignInPhase = SignInPhase.SignedIn;
        return state;
    }

    [Fact]
    public async Task A_missing_telemetry_folder_is_looked_for_again_on_the_game_check()
    {
        var runner = await Started();
        Assert.Equal(GameTelemetryState.FolderMissing, runner.State().Telemetry);

        UseConfig("simhub.json", withStructure: false);
        await GameCheck();

        Assert.Equal(GameTelemetryState.NotSwitchedOn, runner.State().Telemetry);
    }

    [Fact]
    public async Task The_config_is_checked_again_when_the_game_starts()
    {
        UseConfig("app-in-place.json");
        var runner = await Started();

        // Another tool takes the entries out while the game is not running.
        UseConfig("simhub.json", withStructure: false);
        await GameCheck();
        Assert.Equal(GameTelemetryState.InPlace, runner.State().Telemetry);

        _game.Running = true;
        await GameCheck();

        Assert.Equal(GameTelemetryState.NotSwitchedOn, runner.State().Telemetry);
        Assert.True(runner.State().GameRunning);
        Assert.Empty(_udp.OpenPorts);
    }

    [Fact]
    public async Task Three_seconds_without_packets_count_as_no_stage()
    {
        UseConfig("app-in-place.json");
        var runner = await Started();
        _udp.Send(20888, Update(1));
        Assert.True(runner.State().ReceivingPackets);

        _clock.Advance(TimeSpan.FromSeconds(2.5));
        await QuietCheck();
        Assert.True(runner.State().ReceivingPackets);

        _clock.Advance(TimeSpan.FromSeconds(1));
        var changes = 0;
        runner.StatusChanged += () => changes++;
        await QuietCheck();

        Assert.False(runner.State().ReceivingPackets);
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task A_packet_the_decoder_refuses_is_logged_once_per_kind()
    {
        UseConfig("app-in-place.json");
        var runner = await Started();

        _udp.Send(20888, [1, 2, 3]);
        _udp.Send(20888, [1, 2, 3, 4, 5]);
        _udp.Send(20888, Encoding.ASCII.GetBytes("abcd12345678"));
        _udp.Send(20888, Encoding.ASCII.GetBytes("abcd12345678"));

        var lines = LogLines().Where(l => l.StartsWith("Telemetry: ignored", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, lines.Count);
        Assert.False(runner.State().ReceivingPackets);
    }

    [Fact]
    public async Task With_Save_telemetry_on_every_datagram_goes_into_the_runs_save()
    {
        UseConfig("app-in-place.json");
        var runner = await Started();
        _udp.Send(20888, Update(1));

        runner.ChangeAppSettings(s => s.SaveTelemetry = true);
        _clock.Advance(TimeSpan.FromMilliseconds(250));
        _udp.Send(20888, Update(2));
        _udp.Send(20888, [9]);
        await runner.StopAsync();

        var save = Assert.Single(Directory.GetFiles(_paths.TelemetrySavesFolder));
        var packets = TelemetrySaveFile.ReadFile(save).ToList();
        Assert.Equal(2, packets.Count);
        Assert.Equal(Update(2), packets[0].Bytes);
        Assert.Equal(new byte[] { 9 }, packets[1].Bytes);
        Assert.Equal(250, packets[0].Milliseconds);
        Assert.True(new AppSettingsFile(_paths.AppSettingsFile, _ => { }).Load().SaveTelemetry);
    }

    [Fact]
    public async Task Save_telemetry_left_on_in_app_json_saves_from_the_start()
    {
        UseConfig("app-in-place.json");
        new AppSettingsFile(_paths.AppSettingsFile, _ => { }).Save(new AppSettings { SaveTelemetry = true });
        var runner = await Started();

        _udp.Send(20888, Update(1));
        await runner.StopAsync();

        Assert.Single(TelemetrySaveFile.ReadFile(Assert.Single(Directory.GetFiles(_paths.TelemetrySavesFolder))));
    }

    // ---- The game

    [Fact]
    public async Task The_game_check_follows_the_game()
    {
        var runner = await Started();
        Assert.Equal("Not running", runner.Status.Game.Text);

        _game.Running = true;
        await GameCheck();

        Assert.Equal("EA Sports WRC is running", runner.Status.Game.Text);
    }

    // ---- Actions

    [Fact]
    public async Task Tower_on_and_the_test_tower_change_the_row()
    {
        UseConfig("app-in-place.json");
        _signInHttp.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));
        new TokenStore(_paths.SignInFile, new TokenStoreTests.FakeProtector()).Save("fake-refresh-1", DateTimeOffset.UtcNow);
        var runner = await Started();
        await Eventually(() => runner.State().SignInPhase == SignInPhase.SignedIn);

        runner.SetTowerOn(false);
        Assert.Equal("The tower is switched off", runner.Status.Row.Headline);
        Assert.False(runner.Status.Settings.TowerOn);

        runner.SetTowerOn(true);
        runner.ShowTestTower(true);
        Assert.Equal("Showing the test tower", runner.Status.Row.Headline);

        runner.ShowTestTower(false);
        Assert.Equal("Waiting for the game", runner.Status.Row.Headline);
    }

    [Fact]
    public async Task Settings_change_and_reset_through_the_runner()
    {
        var runner = await Started();

        runner.ChangeSettings(s => s.SizePercent = 150);
        Assert.Equal(150, runner.Status.Settings.SizePercent);

        runner.ResetAppearance();
        Assert.Equal(100, runner.Status.Settings.SizePercent);
    }

    [Fact]
    public async Task Loading_clubs_without_a_tower_says_why()
    {
        _web.Taken.Add(PluginSettings.DefaultPort);
        var runner = await StartedPastTheWait();

        var result = await runner.LoadClubsAsync();

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task Signing_in_and_out_go_through_the_sign_in_window()
    {
        var runner = await Started();
        await Eventually(() => runner.State().SignInPhase == SignInPhase.SignedOut);
        _browser.WindowCookies.Enqueue("fake-refresh-1");
        _signInHttp.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));

        await runner.SignInAsync();

        Assert.Equal("Signed in as Player 17", runner.Status.RaceNet.Text);

        _signInHttp.Status(HttpStatusCode.OK);
        await runner.SignOutAsync();

        Assert.Equal("Not signed in", runner.Status.RaceNet.Text);
        Assert.Equal(1, _browser.Clears);
    }

    // ---- Notifications

    [Fact]
    public async Task The_first_minimise_notice_shows_once_ever()
    {
        var runner = await Started();

        runner.SetInTray(true);
        runner.SetInTray(false);
        runner.SetInTray(true);
        await runner.StopAsync();
        var again = await Started();
        again.SetInTray(true);

        Assert.Equal(new[] { AppNotifications.TrayNoticeTitle }, _notifier.Shown.Select(n => n.Title));
        Assert.True(new AppSettingsFile(_paths.AppSettingsFile, _ => { }).Load().TrayNoticeShown);
    }

    [Fact]
    public async Task Sign_in_again_is_raised_only_in_the_tray_with_the_apps_wording()
    {
        new AppSettingsFile(_paths.AppSettingsFile, _ => { }).Save(new AppSettings { TrayNoticeShown = true });
        new TokenStore(_paths.SignInFile, new TokenStoreTests.FakeProtector()).Save("fake-refresh-old", DateTimeOffset.UtcNow);
        _signInHttp.Status(HttpStatusCode.NoContent);

        var runner = await Started();
        await Eventually(() => runner.State().SignInPhase == SignInPhase.NeedsSignIn);
        Assert.Empty(_notifier.Shown);
        Assert.Equal("Sign in again", runner.Status.Row.Headline);

        runner.SetInTray(true);

        var note = Assert.Single(_notifier.Shown);
        Assert.Equal("WRC rival tower: sign in to RaceNet", note.Title);
        Assert.Equal("Open WRC rival tower and use Sign in to RaceNet. RaceNet did not accept the token.", note.Text);
    }

    [Fact]
    public async Task A_new_release_shows_the_banner_and_notifies_once_across_runs()
    {
        _github.Json("{\"tag_name\":\"v1.4.0\"}");
        _github.Json("{\"tag_name\":\"v1.4.0\"}");

        var first = await Started(release: "v1.3.0");
        await Eventually(() => first.Status.Update != null);
        await Eventually(() => File.Exists(_paths.UpdateNotifiedFile));
        await first.StopAsync();
        var second = await Started(release: "v1.3.0");
        await Eventually(() => second.Status.Update != null);

        Assert.Equal("v1.4.0", second.Status.Update!.Tag);
        var note = Assert.Single(_notifier.Shown);
        Assert.Equal("WRC rival tower v1.4.0 is out", note.Title);
        Assert.Equal(new Uri("https://github.com/soend/wrc-rival-overlay/releases/tag/v1.4.0"), note.Page);
    }

    // ---- Exit

    [Fact]
    public async Task Exit_saves_the_settings_and_the_token_before_the_web_port_closes()
    {
        UseConfig("app-in-place.json");
        new TokenStore(_paths.SignInFile, new TokenStoreTests.FakeProtector()).Save("fake-refresh-1", DateTimeOffset.UtcNow);
        _signInHttp.Json(FakeHttp.Tokens("access-1", "fake-refresh-2"));
        var runner = await Started();
        await Eventually(() => runner.State().SignInPhase == SignInPhase.SignedIn);
        runner.ChangeSettings(s => s.RivalsPerSide = 3);
        runner.ChangeAppSettings(s => s.WindowWidth = 1234);
        (string? Token, int Rivals, double? Width, bool TelemetryOpen)? atClose = null;
        _web.Closing = port =>
        {
            if (port != PluginSettings.DefaultPort)
                return;
            atClose = (new TokenStore(_paths.SignInFile, new TokenStoreTests.FakeProtector()).Load().RefreshToken,
                (int)JObject.Parse(File.ReadAllText(_paths.SettingsFile))["RivalsPerSide"]!,
                new AppSettingsFile(_paths.AppSettingsFile, _ => { }).Load().WindowWidth,
                _udp.OpenPorts.Count > 0);
        };

        await runner.StopAsync();

        Assert.Equal(("fake-refresh-2", 3, (double?)1234, false), atClose);
        Assert.Empty(_web.OpenPorts);
        Assert.Empty(_udp.OpenPorts);
        Assert.Empty(_timers.Running);
        Assert.Equal("Stopped.", LogLines().Last());
    }

    [Fact]
    public async Task Exit_before_the_start_has_finished_waits_for_it()
    {
        var runner = Runner();
        var start = runner.StartAsync();

        await runner.StopAsync();
        await start;

        Assert.Empty(_web.OpenPorts);
        Assert.Empty(_timers.Running);
    }

    // ---- Fix round 1

    [Fact]
    public async Task Exit_returns_to_the_caller_at_once_and_runs_on_the_thread_pool()
    {
        UseConfig("app-in-place.json");
        var runner = await Started();
        using var hold = new ManualResetEventSlim();
        _udp.HoldClose = hold;
        Task? stop = null;
        var caller = new Thread(() => stop = runner.StopAsync());

        caller.Start();
        var returned = caller.Join(TimeSpan.FromSeconds(2));
        hold.Set();
        caller.Join();
        await stop!;

        Assert.True(returned, "StopAsync blocked its caller while the telemetry port closed.");
        Assert.Empty(_udp.OpenPorts);
    }

    [Fact]
    public async Task Status_changes_during_the_exit_come_from_another_thread_than_the_callers()
    {
        var runner = await Started();
        var callerId = -1;
        var all = 0;
        var fromCaller = 0;
        runner.StatusChanged += () =>
        {
            Interlocked.Increment(ref all);
            if (Environment.CurrentManagedThreadId == Volatile.Read(ref callerId))
                Interlocked.Increment(ref fromCaller);
        };
        Task? stop = null;
        // A thread of its own, which the thread pool can never hand the exit's work to.
        var caller = new Thread(() =>
        {
            Volatile.Write(ref callerId, Environment.CurrentManagedThreadId);
            stop = runner.StopAsync();
        });

        caller.Start();
        caller.Join();
        await stop!;

        Assert.True(all > 0, "The exit raised no status change, so the test saw nothing.");
        Assert.Equal(0, fromCaller);
    }

    [Fact]
    public async Task An_exit_during_the_start_leaves_nothing_running()
    {
        UseConfig("app-in-place.json");
        _github.Json("{\"tag_name\":\"v1.4.0\"}");
        using var hold = new ManualResetEventSlim();
        _web.HoldOpen = (PluginSettings.DefaultPort, hold);
        var runner = Runner(release: "v1.3.0");
        var start = runner.StartAsync();
        await Eventually(() => _web.Holding);

        var stop = runner.StopAsync();
        hold.Set();
        await stop;
        await start;
        await Task.Delay(200);

        Assert.Empty(_udp.OpenPorts);
        Assert.Empty(_web.OpenPorts);
        Assert.Empty(_timers.Running);
        Assert.DoesNotContain(0, _web.Asked);
        Assert.Empty(_github.Sent);
        Assert.Null(runner.Status.TestPreviewAddress);
    }

    [Fact]
    public async Task A_timer_tick_queued_before_the_exit_does_nothing_after_it()
    {
        UseConfig("app-in-place.json");
        var runner = await Started();
        _udp.Send(20888, Update(1));
        _clock.Advance(TimeSpan.FromSeconds(10));
        _game.Running = true;
        await runner.StopAsync();
        var changes = 0;
        runner.StatusChanged += () => changes++;

        await _timers.TickStopped(AppRunner.QuietCheckInterval);
        await _timers.TickStopped(AppRunner.GameCheckInterval);

        Assert.Equal(0, changes);
        Assert.True(runner.State().ReceivingPackets);
        Assert.False(runner.State().GameRunning);
    }

    [Fact]
    public async Task A_game_check_that_throws_is_logged_and_does_not_fault_its_tick()
    {
        var runner = await Started();
        _game.Throw = true;

        await GameCheck();
        await GameCheck();

        Assert.Single(LogLines(), l => l.StartsWith("The game check failed: ", StringComparison.Ordinal));
        _game.Throw = false;
        _game.Running = true;
        await GameCheck();
        Assert.True(runner.State().GameRunning);
    }

    [Fact]
    public async Task Entries_on_a_port_UDP_cannot_use_get_a_free_port_when_switched_on()
    {
        UseConfig("app-in-place.json");
        File.WriteAllText(ConfigPath, File.ReadAllText(ConfigPath).Replace("\"port\": 20888", "\"port\": 0", StringComparison.Ordinal));
        var runner = await Started();
        Assert.Null(runner.State().TelemetryPort);

        await runner.SwitchTelemetryOn();

        Assert.Equal(new[] { 20888 }, _udp.OpenPorts);
        Assert.Equal(GameTelemetryState.InPlace, runner.State().Telemetry);
        Assert.DoesNotContain(0, _udp.Probed);
    }

    [Fact]
    public async Task A_clock_that_steps_back_after_the_start_saves_time_0_not_a_negative_time()
    {
        UseConfig("app-in-place.json");
        new AppSettingsFile(_paths.AppSettingsFile, _ => { }).Save(new AppSettings { SaveTelemetry = true });
        var runner = await Started();

        _clock.Advance(TimeSpan.FromSeconds(-5));
        _udp.Send(20888, Update(1));
        await runner.StopAsync();

        var packet = Assert.Single(TelemetrySaveFile.ReadFile(Assert.Single(Directory.GetFiles(_paths.TelemetrySavesFolder))));
        Assert.Equal(0, packet.Milliseconds);
    }

    // ---- Stand-ins

    private sealed class Folders(string telemetryFolder) : IGameFolders
    {
        public string TelemetryFolder { get; } = telemetryFolder;
    }

    private sealed class Finder(AppRunnerTests tests) : ISimHubFinder
    {
        public string? FindFolder()
        {
            tests._simHubLookups++;
            return tests._simHubFolder;
        }
    }

    private sealed class GameProcess : IProcessCheck
    {
        public volatile bool Running;

        public volatile bool Throw;

        public bool IsRunning(string processName) =>
            Throw ? throw new InvalidOperationException("no process list") : Running && processName == "WRC";
    }

    private sealed class TestClock : IClock
    {
        private long _ticks = new DateTimeOffset(2026, 12, 8, 17, 0, 0, TimeSpan.Zero).UtcTicks;

        public DateTimeOffset UtcNow => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);

        /// <summary>Waits never end by themselves, as a long real wait would not within a test.</summary>
        public Task Delay(TimeSpan duration, CancellationToken cancellationToken) => Task.Delay(Timeout.Infinite, cancellationToken);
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

        /// <summary>Ticks the timers of this interval that were stopped, as a callback already queued when they stopped.</summary>
        public Task TickStopped(TimeSpan interval)
        {
            List<Func<Task>> ticks;
            lock (_timers)
                ticks = _timers.Where(t => t.Interval == interval && t.Handle.Disposed).Select(t => t.Tick).ToList();
            return Task.WhenAll(ticks.Select(t => t()));
        }

        public Task Tick(TimeSpan interval)
        {
            List<Func<Task>> ticks;
            lock (_timers)
                ticks = _timers.Where(t => t.Interval == interval && !t.Handle.Disposed).Select(t => t.Tick).ToList();
            return Task.WhenAll(ticks.Select(t => t()));
        }

        private sealed class Handle : IDisposable
        {
            public bool Disposed { get; private set; }

            public void Dispose() => Disposed = true;
        }
    }

    private sealed class WebPorts
    {
        private readonly List<FakeListener> _open = new();

        public HashSet<int> Taken { get; } = new();

        public List<int> Asked { get; } = new();

        /// <summary>Runs as a port closes, before it counts as closed.</summary>
        public Action<int>? Closing { get; set; }

        public IReadOnlyList<int> OpenPorts
        {
            get
            {
                lock (_open)
                    return _open.Where(l => !l.IsClosed && l.Port != 0).Select(l => l.Port).ToList();
            }
        }

        /// <summary>While set, opening this port waits for it, as a slow bind would.</summary>
        public (int Port, ManualResetEventSlim Gate)? HoldOpen { get; set; }

        /// <summary>Set once a caller waits on <see cref="HoldOpen"/>.</summary>
        public volatile bool Holding;

        public IOverlayListener Listen(int port)
        {
            if (HoldOpen is { } hold && hold.Port == port)
            {
                Holding = true;
                hold.Gate.Wait(TimeSpan.FromSeconds(10));
            }
            lock (_open)
            {
                Asked.Add(port);
                if (Taken.Contains(port) || _open.Any(l => !l.IsClosed && l.Port == port && port != 0))
                    throw new HttpListenerException(183, "Another program uses the port.");
                var listener = new FakeListener(port, this);
                _open.Add(listener);
                return listener;
            }
        }

        private sealed class FakeListener(int port, WebPorts ports) : IOverlayListener
        {
            private readonly TaskCompletionSource<IOverlayExchange> _never = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public int Port { get; } = port;

            public bool IsClosed { get; private set; }

            public Task<IOverlayExchange> AcceptAsync() => _never.Task;

            public void Dispose()
            {
                if (IsClosed)
                    return;
                ports.Closing?.Invoke(Port);
                IsClosed = true;
                _never.TrySetException(new ObjectDisposedException(nameof(FakeListener)));
            }
        }
    }

    /// <summary>The telemetry ports. <see cref="Send"/> hands a datagram to whoever listens, on the test's thread.</summary>
    private sealed class UdpPorts
    {
        private readonly List<Port> _open = new();

        public HashSet<int> Taken { get; } = new();

        /// <summary>While set, closing a port waits for it, as joining the listener's thread would.</summary>
        public ManualResetEventSlim? HoldClose { get; set; }

        public IReadOnlyList<int> OpenPorts
        {
            get
            {
                lock (_open)
                    return _open.Where(p => !p.Closed).Select(p => p.Number).ToList();
            }
        }

        public List<int> Probed { get; } = new();

        public IDisposable? Open(int port, Action<byte[]> received, out string? error)
        {
            lock (_open)
            {
                Probed.Add(port);
                if (Taken.Contains(port) || _open.Any(p => !p.Closed && p.Number == port))
                {
                    error = $"Port {port} could not be opened: in use.";
                    return null;
                }
                error = null;
                var opened = new Port(port, received, this);
                _open.Add(opened);
                return opened;
            }
        }

        public void Send(int port, byte[] datagram)
        {
            Port target;
            lock (_open)
                target = _open.Single(p => !p.Closed && p.Number == port);
            target.Received(datagram);
        }

        private sealed class Port(int number, Action<byte[]> received, UdpPorts ports) : IDisposable
        {
            public int Number { get; } = number;

            public Action<byte[]> Received { get; } = received;

            public bool Closed { get; private set; }

            public void Dispose()
            {
                ports.HoldClose?.Wait(TimeSpan.FromSeconds(10));
                Closed = true;
            }
        }
    }

    /// <summary>RaceNet for the account name lookup. Nothing else is asked, since no stage runs.</summary>
    private sealed class NoRaceNet : IRaceNetTransport
    {
        public Task<RaceNetResponse> GetAsync(string path, string accessToken, CancellationToken cancellationToken) =>
            Task.FromResult(new RaceNetResponse(200, "{\"displayName\":\"Player 17\"}"));
    }
}
