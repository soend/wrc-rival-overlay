using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Stages;
using WrcRivalOverlay.Core.Tower;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.Core.Tests.App;

/// <summary>One test per row of the spec's status table, then the order the rows win in, then the ready check.</summary>
public sealed class AppStatusTests
{
    private static readonly StageMatch Match = new("10002", "Club 02",
        new ClubRally("r", "Rally Scandia", RallyStatus.Open, 21, new[]
        {
            new RallyStage("a", 89, "Bergsøytjønn"),
            new RallyStage("b", 95, "Ålgsjø"),
        }), 1);

    private const string Where = "Club 02, Rally Scandia, SS2 Ålgsjø";

    /// <summary>Everything fine: signed in, telemetry on, the game running and a stage with rivals.</summary>
    private static AppState Good() => On(new TowerStatus(TowerStatusKind.Matched, Match, new[] { "Rival01", "Rival02" }),
        Where + ". Rivals: Rival01, Rival02.", StatusTone.Live);

    private static AppState On(TowerStatus tower, string hostLine, StatusTone hostTone = StatusTone.Idle) => new()
    {
        SignInPhase = SignInPhase.SignedIn,
        AccountName = "Player 17",
        SignInLine = "Signed in as Player 17.",
        Telemetry = GameTelemetryState.InPlace,
        TelemetryPort = 20888,
        GameRunning = true,
        ReceivingPackets = true,
        Tower = tower,
        HostStatusLine = hostLine,
        HostStatusTone = hostTone,
        TowerOn = true,
        WebPort = 8889,
    };

    private static void AssertRow(AppState state, string headline, string secondLine, StatusButton button = StatusButton.None)
    {
        var row = AppStatus.Of(state).Row;
        Assert.Equal(headline, row.Headline);
        Assert.Equal(secondLine, row.SecondLine);
        Assert.Equal(button, row.Button);
    }

    [Fact]
    public void Following_a_stage_with_rivals_shows_the_tower_with_the_plugins_line()
    {
        AssertRow(Good(), "Showing the tower", Where + ". Rivals: Rival01, Rival02.");
        Assert.Equal(StatusTone.Live, AppStatus.Of(Good()).Row.Tone);
    }

    [Fact]
    public void Following_a_stage_picking_rivals()
    {
        AssertRow(On(new TowerStatus(TowerStatusKind.Matched, Match), Where + ". Picking rivals."),
            "Picking rivals", Where + ". Picking rivals.");
    }

    [Fact]
    public void More_than_one_club_fits()
    {
        AssertRow(On(new TowerStatus(TowerStatusKind.Ambiguous), "the plugin's line", StatusTone.Problem),
            "More than one club fits this stage", "the plugin's line");
    }

    [Fact]
    public void No_open_rally_on_this_route()
    {
        AssertRow(On(new TowerStatus(TowerStatusKind.NoOpenStageOnRoute), "the plugin's line"), "No matching club rally", "the plugin's line");
    }

    [Fact]
    public void Stage_ended_early()
    {
        AssertRow(On(new TowerStatus(TowerStatusKind.Retired, Match), "the plugin's line"), "Run ended early", "the plugin's line");
    }

    [Theory]
    [InlineData(TowerStatusKind.NoFinishersYet)]
    [InlineData(TowerStatusKind.NoFriendTimes)]
    [InlineData(TowerStatusKind.NoTimeTrialTimes)]
    public void On_a_stage_with_no_rivals(TowerStatusKind kind)
    {
        AssertRow(On(new TowerStatus(kind, Match), "the plugin's line, which says why"), "No rivals on this stage", "the plugin's line, which says why");
    }

    [Fact]
    public void RaceNet_fails()
    {
        AssertRow(On(new TowerStatus(TowerStatusKind.RaceNetError, Match, error: "boom"), "the plugin's line with the error", StatusTone.Problem),
            "RaceNet error", "the plugin's line with the error");
        Assert.Equal(StatusTone.Problem, AppStatus.Of(On(new TowerStatus(TowerStatusKind.RaceNetError), "x", StatusTone.Problem)).Row.Tone);
    }

    [Fact]
    public void Test_tower_showing()
    {
        var state = Good();
        state.TestTowerShowing = true;

        AssertRow(state, "Showing the test tower", "A made-up stage plays on the browser source.");
    }

    [Fact]
    public void Tower_on_is_off()
    {
        var state = Good();
        state.TowerOn = false;

        AssertRow(state, "The tower is switched off", "Tick Tower on to show it again.");
    }

    [Fact]
    public void Game_not_running()
    {
        var state = Good();
        state.GameRunning = false;
        state.ReceivingPackets = false;

        AssertRow(state, "Waiting for the game", "Start EA Sports WRC.");
    }

    [Fact]
    public void Game_running_no_stage()
    {
        var state = Good();
        state.ReceivingPackets = false;

        AssertRow(state, "Waiting for a stage", "The tower appears when a club rally stage or a Time Trial starts.");
    }

    [Fact]
    public void Packets_from_a_game_the_process_check_missed_still_count_as_the_game_running()
    {
        var state = Good();
        state.GameRunning = false;

        AssertRow(state, "Showing the tower", Where + ". Rivals: Rival01, Rival02.");
        Assert.Equal("EA Sports WRC is running", AppStatus.Of(state).Game.Text);
    }

    [Fact]
    public void Packets_the_tower_does_not_follow_are_no_stage()
    {
        AssertRow(On(new TowerStatus(TowerStatusKind.NotInClubStage), "The game is not in a club rally stage or a Time Trial."),
            "Waiting for a stage", "The tower appears when a club rally stage or a Time Trial starts.");
    }

    [Fact]
    public void Telemetry_entries_missing()
    {
        var state = Good();
        state.Telemetry = GameTelemetryState.NotSwitchedOn;
        state.TelemetryPort = null;

        AssertRow(state, "Telemetry is not switched on",
            "The game does not send its stage data to the app yet. One click adds it to the game's config.", StatusButton.SwitchTelemetryOn);
    }

    [Fact]
    public void Entries_added_after_the_game_started()
    {
        var state = Good();
        state.RestartNeeded = true;
        state.ReceivingPackets = false;

        AssertRow(state, "Restart the game to switch telemetry on", "The game reads its config only when it starts.");
    }

    [Fact]
    public void Telemetry_port_taken_by_another_entry()
    {
        var state = Good();
        state.Telemetry = GameTelemetryState.PortTaken;
        state.TelemetryPort = 20901;

        AssertRow(state, "Another program uses port 20901", "One click moves the app's telemetry to a free port.", StatusButton.MoveTelemetryToFreePort);
    }

    [Fact]
    public void Telemetry_port_that_cannot_be_opened()
    {
        var state = Good();
        state.TelemetryPortBlocked = true;

        AssertRow(state, "Another program uses port 20888", "One click moves the app's telemetry to a free port.", StatusButton.MoveTelemetryToFreePort);
    }

    [Fact]
    public void Telemetry_folder_missing()
    {
        var state = Good();
        state.Telemetry = GameTelemetryState.FolderMissing;
        state.TelemetryPort = null;

        AssertRow(state, "Start the game once", "The game makes its telemetry folder on its first start. Then come back here.");
    }

    [Fact]
    public void Config_json_unreadable()
    {
        var state = Good();
        state.Telemetry = GameTelemetryState.ConfigDamaged;
        state.TelemetryPort = null;

        AssertRow(state, "The game's telemetry config is damaged",
            "The app changed nothing. Fix or delete config.json in the game's telemetry folder.");
    }

    [Fact]
    public void A_failed_write_keeps_the_rows_headline_and_button_and_says_so()
    {
        var state = Good();
        state.Telemetry = GameTelemetryState.NotSwitchedOn;
        state.ConfigWriteFailed = true;

        AssertRow(state, "Telemetry is not switched on", "The app could not change the game's config. See the log.", StatusButton.SwitchTelemetryOn);
    }

    [Fact]
    public void A_failed_remove_shows_on_the_telemetry_line_where_its_control_is()
    {
        var state = Good();
        state.ConfigWriteFailed = true;

        var status = AppStatus.Of(state);

        Assert.Equal("The app could not change the game's config. See the log.", status.ConfigWriteProblem);
        Assert.Equal(("Switched on, port 20888", ReadyMark.NeedsAttention), (status.Telemetry.Text, status.Telemetry.Mark));
    }

    [Fact]
    public void A_failed_write_the_row_already_shows_is_not_said_twice()
    {
        var state = Good();
        state.Telemetry = GameTelemetryState.NotSwitchedOn;
        state.ConfigWriteFailed = true;

        Assert.Null(AppStatus.Of(state).ConfigWriteProblem);

        state.SignInPhase = SignInPhase.SignedOut;
        Assert.Equal("The app could not change the game's config. See the log.", AppStatus.Of(state).ConfigWriteProblem);
    }

    [Fact]
    public void Without_a_failed_write_the_telemetry_line_has_nothing_under_it()
    {
        Assert.Null(AppStatus.Of(Good()).ConfigWriteProblem);
    }

    [Fact]
    public void Never_signed_in()
    {
        var state = Good();
        state.SignInPhase = SignInPhase.SignedOut;
        state.SignInLine = SignInText.NotSignedIn;

        AssertRow(state, "Not signed in", "Sign in with your EA account to see your rivals.", StatusButton.SignIn);
    }

    [Fact]
    public void Sign_in_ran_out_gives_the_reason_as_the_plugin_gives_it()
    {
        var state = Good();
        state.SignInPhase = SignInPhase.NeedsSignIn;
        state.SignInLine = "Sign in again: RaceNet did not accept the token.";

        AssertRow(state, "Sign in again", "RaceNet did not accept the token.", StatusButton.SignIn);
    }

    [Fact]
    public void Sign_in_ran_out_after_a_failed_window_shows_the_windows_line()
    {
        var state = Good();
        state.SignInPhase = SignInPhase.NeedsSignIn;
        state.SignInLine = "The sign-in window did not work: no WebView2.";

        AssertRow(state, "Sign in again", "The sign-in window did not work: no WebView2.", StatusButton.SignIn);
    }

    [Fact]
    public void Checking_sign_in_at_start()
    {
        var state = Good();
        state.SignInPhase = SignInPhase.Checking;

        AssertRow(state, "Checking RaceNet sign-in", "Checking the sign-in with RaceNet.");
    }

    [Fact]
    public void Before_the_app_takes_charge_the_sign_in_shows_as_being_checked()
    {
        var state = Good();
        state.Starting = true;
        state.SignInPhase = SignInPhase.SignedOut;
        state.Telemetry = GameTelemetryState.NotSwitchedOn;

        var status = AppStatus.Of(state);

        AssertRow(state, "Checking RaceNet sign-in", "Checking the sign-in with RaceNet.");
        Assert.Equal(StatusTone.Idle, status.Row.Tone);
        Assert.Equal(("Checking the sign-in", ReadyMark.Waiting), (status.RaceNet.Text, status.RaceNet.Mark));
    }

    [Fact]
    public void Silent_renewal_under_way()
    {
        var state = Good();
        state.SignInPhase = SignInPhase.RenewingSilently;

        AssertRow(state, "Renewing RaceNet sign-in", "The RaceNet sign-in ran out. Renewing it out of sight.");
    }

    [Fact]
    public void Sign_in_window_open()
    {
        var state = Good();
        state.SignInPhase = SignInPhase.WaitingForWindow;

        AssertRow(state, "Signing in to RaceNet", "Sign in with your EA account in the window that opened.");
    }

    [Fact]
    public void Web_port_taken()
    {
        var state = Good();
        state.WebPortTaken = true;
        state.WebPort = 8890;

        AssertRow(state, "Another program is serving on port 8890",
            "If SimHub is running, update the WRC rival tower plugin there or switch it off. The app starts by itself when the port is free.");
        Assert.Equal(StatusTone.Problem, AppStatus.Of(state).Row.Tone);
    }

    [Fact]
    public void A_retrying_renewal_shows_only_on_the_ready_check()
    {
        var state = Good();
        state.SignInPhase = SignInPhase.Retrying;

        var status = AppStatus.Of(state);

        Assert.Equal("Showing the tower", status.Row.Headline);
        Assert.Equal(("Signed in, retrying renewal", ReadyMark.Waiting), (status.RaceNet.Text, status.RaceNet.Mark));
    }

    /// <summary>
    /// Every problem at once, then each fixed in turn: web port taken, sign-in, telemetry, Tower on is off, test tower
    /// showing, game, stage.
    /// </summary>
    [Fact]
    public void When_several_apply_the_row_shows_the_first_in_the_spec_order()
    {
        var state = Good();
        state.WebPortTaken = true;
        state.SignInPhase = SignInPhase.SignedOut;
        state.Telemetry = GameTelemetryState.NotSwitchedOn;
        state.TowerOn = false;
        state.TestTowerShowing = true;
        state.GameRunning = false;
        state.ReceivingPackets = false;
        var headlines = new List<string>();

        headlines.Add(AppStatus.Of(state).Row.Headline);
        state.WebPortTaken = false;
        headlines.Add(AppStatus.Of(state).Row.Headline);
        state.SignInPhase = SignInPhase.Checking;
        headlines.Add(AppStatus.Of(state).Row.Headline);
        state.SignInPhase = SignInPhase.SignedIn;
        headlines.Add(AppStatus.Of(state).Row.Headline);
        state.Telemetry = GameTelemetryState.InPlace;
        headlines.Add(AppStatus.Of(state).Row.Headline);
        state.TowerOn = true;
        headlines.Add(AppStatus.Of(state).Row.Headline);
        state.TestTowerShowing = false;
        headlines.Add(AppStatus.Of(state).Row.Headline);
        state.GameRunning = true;
        headlines.Add(AppStatus.Of(state).Row.Headline);
        state.ReceivingPackets = true;
        headlines.Add(AppStatus.Of(state).Row.Headline);

        Assert.Equal(new[]
        {
            "Another program is serving on port 8889",
            "Not signed in",
            "Checking RaceNet sign-in",
            "Telemetry is not switched on",
            "The tower is switched off",
            "Showing the test tower",
            "Waiting for the game",
            "Waiting for a stage",
            "Showing the tower",
        }, headlines);
    }

    [Fact]
    public void Problems_are_marked_as_problems_and_waits_are_not()
    {
        var state = Good();
        state.SignInPhase = SignInPhase.SignedOut;
        Assert.Equal(StatusTone.Problem, AppStatus.Of(state).Row.Tone);
        state.SignInPhase = SignInPhase.Checking;
        Assert.Equal(StatusTone.Idle, AppStatus.Of(state).Row.Tone);
        state.SignInPhase = SignInPhase.SignedIn;
        state.Telemetry = GameTelemetryState.FolderMissing;
        Assert.Equal(StatusTone.Problem, AppStatus.Of(state).Row.Tone);
        state.Telemetry = GameTelemetryState.InPlace;
        state.ReceivingPackets = false;
        Assert.Equal(StatusTone.Idle, AppStatus.Of(state).Row.Tone);
        state.TestTowerShowing = true;
        Assert.Equal(StatusTone.Live, AppStatus.Of(state).Row.Tone);
    }

    [Fact]
    public void The_tray_tooltip_names_the_tower_and_the_headline()
    {
        Assert.Equal("WRC rival tower: Showing the tower", AppStatus.Of(Good()).TrayTooltip);
    }

    [Fact]
    public void The_RaceNet_line_names_the_account_only_when_signed_in_as_it()
    {
        var state = Good();
        state.SignInPhase = SignInPhase.SignedIn;
        state.AccountName = "Player 17";
        Assert.Equal("Player 17", AppStatus.Of(state).RaceNet.Name);

        state.AccountName = null;
        Assert.Null(AppStatus.Of(state).RaceNet.Name);

        state.AccountName = "Player 17";
        state.SignInPhase = SignInPhase.NeedsSignIn;
        Assert.Null(AppStatus.Of(state).RaceNet.Name);
        state.SignInPhase = SignInPhase.Retrying;
        Assert.Null(AppStatus.Of(state).RaceNet.Name);
    }

    [Fact]
    public void Only_the_RaceNet_line_has_a_name()
    {
        var status = AppStatus.Of(Good());
        Assert.Null(status.Telemetry.Name);
        Assert.Null(status.Game.Name);
        Assert.Null(status.Stage.Name);
    }

    [Theory]
    [InlineData(SignInPhase.SignedIn, "Player 17", "Signed in as Player 17", ReadyMark.Fine)]
    [InlineData(SignInPhase.SignedIn, null, "Signed in", ReadyMark.Fine)]
    [InlineData(SignInPhase.SignedOut, null, "Not signed in", ReadyMark.NeedsAttention)]
    [InlineData(SignInPhase.NeedsSignIn, "Player 17", "Sign in again", ReadyMark.NeedsAttention)]
    [InlineData(SignInPhase.Checking, null, "Checking the sign-in", ReadyMark.Waiting)]
    [InlineData(SignInPhase.RenewingSilently, null, "Renewing the sign-in", ReadyMark.Waiting)]
    [InlineData(SignInPhase.WaitingForWindow, null, "Signing in", ReadyMark.Waiting)]
    [InlineData(SignInPhase.Retrying, "Player 17", "Signed in, retrying renewal", ReadyMark.Waiting)]
    public void The_RaceNet_line(SignInPhase phase, string? name, string text, ReadyMark mark)
    {
        var state = Good();
        state.SignInPhase = phase;
        state.AccountName = name;

        var line = AppStatus.Of(state).RaceNet;

        Assert.Equal((text, mark), (line.Text, line.Mark));
    }

    [Theory]
    [InlineData(GameTelemetryState.InPlace, false, false, "Switched on, port 20888", ReadyMark.Fine)]
    [InlineData(GameTelemetryState.NotSwitchedOn, false, false, "Not switched on", ReadyMark.NeedsAttention)]
    [InlineData(GameTelemetryState.InPlace, true, false, "Restart the game to switch it on", ReadyMark.NeedsAttention)]
    [InlineData(GameTelemetryState.PortTaken, false, false, "Port 20888 is used by another program", ReadyMark.NeedsAttention)]
    [InlineData(GameTelemetryState.InPlace, false, true, "Port 20888 is used by another program", ReadyMark.NeedsAttention)]
    [InlineData(GameTelemetryState.FolderMissing, false, false, "Start the game once", ReadyMark.NeedsAttention)]
    [InlineData(GameTelemetryState.ConfigDamaged, false, false, "Config file is damaged", ReadyMark.NeedsAttention)]
    public void The_game_telemetry_line(GameTelemetryState telemetry, bool restart, bool blocked, string text, ReadyMark mark)
    {
        var state = Good();
        state.Telemetry = telemetry;
        state.RestartNeeded = restart;
        state.TelemetryPortBlocked = blocked;

        var line = AppStatus.Of(state).Telemetry;

        Assert.Equal((text, mark), (line.Text, line.Mark));
    }

    [Fact]
    public void Before_the_first_check_the_telemetry_line_waits()
    {
        var state = Good();
        state.Telemetry = null;
        state.TelemetryPort = null;

        var status = AppStatus.Of(state);

        Assert.Equal(("Not switched on", ReadyMark.Waiting), (status.Telemetry.Text, status.Telemetry.Mark));
        Assert.Equal("Showing the tower", status.Row.Headline);
    }

    [Fact]
    public void The_game_line()
    {
        var state = Good();
        Assert.Equal(("EA Sports WRC is running", ReadyMark.Fine), (AppStatus.Of(state).Game.Text, AppStatus.Of(state).Game.Mark));
        state.GameRunning = false;
        state.ReceivingPackets = false;
        Assert.Equal(("Not running", ReadyMark.Waiting), (AppStatus.Of(state).Game.Text, AppStatus.Of(state).Game.Mark));
    }

    [Fact]
    public void The_stage_line_words_the_stage_as_the_plugin_does()
    {
        Assert.Equal((Where, ReadyMark.Fine), (AppStatus.Of(Good()).Stage.Text, AppStatus.Of(Good()).Stage.Mark));

        var timeTrial = On(new TowerStatus(TowerStatusKind.Matched, timeTrial: new TimeTrialRoute(89, "Bergsøytjønn", false, false)), "x");
        Assert.Equal("Time Trial, Bergsøytjønn, dry", AppStatus.Of(timeTrial).Stage.Text);

        var waiting = Good();
        waiting.ReceivingPackets = false;
        Assert.Equal(("No stage yet", ReadyMark.Waiting), (AppStatus.Of(waiting).Stage.Text, AppStatus.Of(waiting).Stage.Mark));
    }

    [Fact]
    public void Every_ready_check_line_shows_whatever_the_row_shows()
    {
        var state = Good();
        state.WebPortTaken = true;

        var status = AppStatus.Of(state);

        Assert.Equal("Signed in as Player 17", status.RaceNet.Text);
        Assert.Equal("Switched on, port 20888", status.Telemetry.Text);
        Assert.Equal("EA Sports WRC is running", status.Game.Text);
        Assert.Equal(Where, status.Stage.Text);
    }

    [Fact]
    public void The_snapshot_carries_what_the_window_shows_besides_the_row()
    {
        var release = PluginRelease.FromTag("v9.0.0");
        var state = Good();
        state.Update = release;
        state.BrowserSourceAddress = "http://127.0.0.1:8889/";
        state.TestPreviewAddress = "http://127.0.0.1:51000/";
        state.TestPreviewStep = 4;
        state.CanSignIn = false;
        state.CanSignOut = true;

        var status = AppStatus.Of(state);

        Assert.Same(release, status.Update);
        Assert.Equal("http://127.0.0.1:8889/", status.BrowserSourceAddress);
        Assert.Equal("http://127.0.0.1:51000/", status.TestPreviewAddress);
        Assert.Equal(4, status.TestPreviewStep);
        Assert.Equal(20888, status.TelemetryPort);
        Assert.False(status.CanSignIn);
        Assert.True(status.CanSignOut);
    }

    [Theory]
    [InlineData(GameTelemetryState.InPlace, true)]
    [InlineData(GameTelemetryState.PortTaken, true)]
    [InlineData(GameTelemetryState.NotSwitchedOn, false)]
    [InlineData(GameTelemetryState.FolderMissing, false)]
    [InlineData(GameTelemetryState.ConfigDamaged, false)]
    public void Remove_from_the_games_config_is_offered_while_the_entries_are_in_place(GameTelemetryState telemetry, bool offered)
    {
        var state = Good();
        state.Telemetry = telemetry;

        Assert.Equal(offered, AppStatus.Of(state).CanRemoveTelemetry);
    }

    [Fact]
    public void Remove_from_the_games_config_is_not_offered_before_the_first_check()
    {
        var state = Good();
        state.Telemetry = null;

        Assert.False(AppStatus.Of(state).CanRemoveTelemetry);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_snapshot_says_whether_the_test_tower_plays(bool showing)
    {
        var state = Good();
        state.TestTowerShowing = showing;

        Assert.Equal(showing, AppStatus.Of(state).TestTowerShowing);
    }

    [Theory]
    [InlineData(SignInPhase.SignedIn, true)]
    [InlineData(SignInPhase.Retrying, true)]
    [InlineData(SignInPhase.SignedOut, false)]
    [InlineData(SignInPhase.NeedsSignIn, false)]
    [InlineData(SignInPhase.Checking, false)]
    [InlineData(SignInPhase.RenewingSilently, false)]
    [InlineData(SignInPhase.WaitingForWindow, false)]
    public void The_snapshot_says_whether_the_app_is_signed_in_whatever_sign_out_may_do_now(SignInPhase phase, bool signedIn)
    {
        var state = Good();
        state.SignInPhase = phase;
        state.CanSignOut = false;

        Assert.Equal(signedIn, AppStatus.Of(state).IsSignedIn);
    }

    [Fact]
    public void The_tower_picture_shows_the_browser_source_while_the_app_serves_it()
    {
        var state = Good();
        state.BrowserSourceAddress = "http://127.0.0.1:8889/";

        Assert.Equal("http://127.0.0.1:8889/", AppStatus.Of(state).TowerPictureAddress);
    }

    [Fact]
    public void The_tower_picture_shows_nothing_while_another_program_serves_on_the_port()
    {
        var state = Good();
        state.WebPortTaken = true;
        state.BrowserSourceAddress = "http://127.0.0.1:8889/";

        Assert.Null(AppStatus.Of(state).TowerPictureAddress);
    }
}
