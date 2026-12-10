using WrcRivalOverlay.Core.Tower;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>The one button the status row can show, which fixes what the row reports.</summary>
    public enum StatusButton
    {
        None,
        SwitchTelemetryOn,
        MoveTelemetryToFreePort,
        SignIn,
    }

    /// <summary>The mark in front of a ready check line.</summary>
    public enum ReadyMark
    {
        Fine,
        Waiting,
        NeedsAttention,
    }

    /// <summary>The coloured row at the top of the Dashboard.</summary>
    public sealed class StatusRow
    {
        public StatusRow(string headline, string secondLine, StatusTone tone, StatusButton button = StatusButton.None)
        {
            Headline = headline;
            SecondLine = secondLine;
            Tone = tone;
            Button = button;
        }

        public string Headline { get; }

        public string SecondLine { get; }

        /// <summary>The row's colour: live, a problem, or neither.</summary>
        public StatusTone Tone { get; }

        public StatusButton Button { get; }
    }

    /// <summary>One line of the ready check.</summary>
    public sealed class ReadyLine
    {
        public ReadyLine(string text, ReadyMark mark, string? name = null)
        {
            Text = text;
            Mark = mark;
            Name = name;
        }

        public string Text { get; }

        /// <summary>
        /// The end of <see cref="Text"/> that the Dashboard draws larger and bolder, such as the RaceNet account's
        /// name. Null when the line has none.
        /// </summary>
        public string? Name { get; }

        public ReadyMark Mark { get; }
    }

    /// <summary>
    /// Everything the Dashboard and the tray read, as plain values. <see cref="AppRunner"/> fills one from its parts;
    /// tests fill it by hand.
    /// </summary>
    public sealed class AppState
    {
        /// <summary>
        /// The app has yet to take charge: it starts, and waits a few seconds for the web port while a plugin stands
        /// down. The sign-in is not checked yet.
        /// </summary>
        public bool Starting { get; set; }

        /// <summary>Another program serves on <see cref="WebPort"/>, so the app waits.</summary>
        public bool WebPortTaken { get; set; }

        public int WebPort { get; set; } = PluginSettings.DefaultPort;

        public SignInPhase SignInPhase { get; set; } = SignInPhase.SignedOut;

        /// <summary>The sign-in session's line, which holds the reason when the Driver has to sign in again.</summary>
        public string SignInLine { get; set; } = SignInText.NotSignedIn;

        public string? AccountName { get; set; }

        /// <summary>The state of the app's entries in the game's config, or null before the first check.</summary>
        public GameTelemetryState? Telemetry { get; set; }

        /// <summary>The port the app's entries name, which the app listens on.</summary>
        public int? TelemetryPort { get; set; }

        /// <summary>The entries are in place, but the app could not open their port.</summary>
        public bool TelemetryPortBlocked { get; set; }

        /// <summary>The app's last change to the game's config failed, and the entries are still as they were then.</summary>
        public bool ConfigWriteFailed { get; set; }

        public bool RestartNeeded { get; set; }

        public bool GameRunning { get; set; }

        /// <summary>A packet came in the last three seconds.</summary>
        public bool ReceivingPackets { get; set; }

        public TowerStatus? Tower { get; set; }

        /// <summary>Host's status line, which is the second line while the game is on a stage.</summary>
        public string HostStatusLine { get; set; } = "";

        public StatusTone HostStatusTone { get; set; }

        public bool TowerOn { get; set; } = true;

        public bool TestTowerShowing { get; set; }

        /// <summary>A newer release, for the Dashboard's banner, or null.</summary>
        public PluginRelease? Update { get; set; }

        public string BrowserSourceAddress { get; set; } = OverlayHost.AddressFor(PluginSettings.DefaultPort);

        public string? TestPreviewAddress { get; set; }

        /// <summary>The step of the test tower the local test preview shows.</summary>
        public int TestPreviewStep { get; set; } = TestTowerPreview.FullTowerStep;

        public bool CanSignIn { get; set; }

        public bool CanSignOut { get; set; }

        public PluginSettings Settings { get; set; } = new PluginSettings();

        public AppSettings AppSettings { get; set; } = new AppSettings();
    }

    /// <summary>
    /// What the Dashboard and the tray show, worked out from an <see cref="AppState"/> with no other input: the status
    /// row, the four ready check lines, the tray's tooltip, and the values the window shows as they are.
    /// </summary>
    public sealed class AppStatus
    {
        public const string Name = "WRC rival tower";

        /// <summary>The second line a failed change to the game's config gives.</summary>
        public const string ConfigWriteFailedLine = "The app could not change the game's config. See the log.";

        private AppStatus(AppState state, StatusRow row, ReadyLine raceNet, ReadyLine telemetry, ReadyLine game, ReadyLine stage)
        {
            Row = row;
            RaceNet = raceNet;
            Telemetry = telemetry;
            Game = game;
            Stage = stage;
            TrayTooltip = Name + ": " + row.Headline;
            ConfigWriteProblem = state.ConfigWriteFailed && row.SecondLine != ConfigWriteFailedLine ? ConfigWriteFailedLine : null;
            Update = state.Update;
            BrowserSourceAddress = state.BrowserSourceAddress;
            TestPreviewAddress = state.TestPreviewAddress;
            TestPreviewStep = state.TestPreviewStep;
            TelemetryPort = state.TelemetryPort;
            CanRemoveTelemetry = state.Telemetry == GameTelemetryState.InPlace || state.Telemetry == GameTelemetryState.PortTaken;
            TestTowerShowing = state.TestTowerShowing;
            IsSignedIn = state.SignInPhase == SignInPhase.SignedIn || state.SignInPhase == SignInPhase.Retrying;
            TowerPictureAddress = state.WebPortTaken ? null : state.BrowserSourceAddress;
            CanSignIn = state.CanSignIn;
            CanSignOut = state.CanSignOut;
            Settings = state.Settings;
            AppSettings = state.AppSettings;
        }

        public StatusRow Row { get; }

        public ReadyLine RaceNet { get; }

        public ReadyLine Telemetry { get; }

        public ReadyLine Game { get; }

        public ReadyLine Stage { get; }

        public string TrayTooltip { get; }

        /// <summary>A newer release for the banner, or null.</summary>
        public PluginRelease? Update { get; }

        /// <summary>The address for Streamlabs or OBS, which the Dashboard's picture of the tower shows too.</summary>
        public string BrowserSourceAddress { get; }

        /// <summary>The Appearance tab's local test preview, never on the stream's address. Null until it serves.</summary>
        public string? TestPreviewAddress { get; }

        /// <summary>The step of the test tower the Appearance tab's picture shows, 0 to <see cref="TestTowerPreview.StandingsStep"/>.</summary>
        public int TestPreviewStep { get; }

        /// <summary>The port the app's telemetry entries name, or null when there are none.</summary>
        public int? TelemetryPort { get; }

        /// <summary>
        /// Under the telemetry line, where "Remove from the game's config" sits: that the app's last change to the
        /// game's config failed, when the status row does not say so already. Null otherwise.
        /// </summary>
        public string? ConfigWriteProblem { get; }

        /// <summary>The app's entries are in the game's config, so "Remove from the game's config" has something to remove.</summary>
        public bool CanRemoveTelemetry { get; }

        /// <summary>The test tower plays on the browser source.</summary>
        public bool TestTowerShowing { get; }

        /// <summary>
        /// RaceNet is signed in, so the ready check shows Sign out. Whether Sign out works now is
        /// <see cref="CanSignOut"/>: not while another program holds the web port.
        /// </summary>
        public bool IsSignedIn { get; }

        /// <summary>
        /// The page the Dashboard's live picture shows: the browser source while the app serves it, and null while
        /// another program serves on the port, whose page is not the app's to show.
        /// </summary>
        public string? TowerPictureAddress { get; }

        public bool CanSignIn { get; }

        public bool CanSignOut { get; }

        /// <summary>The shared settings. A copy: change them through <see cref="AppRunner.ChangeSettings"/>.</summary>
        public PluginSettings Settings { get; }

        /// <summary>The app's own settings. A copy: change them through <see cref="AppRunner.ChangeAppSettings"/>.</summary>
        public AppSettings AppSettings { get; }

        public static AppStatus Of(AppState state)
        {
            var gameRunning = state.GameRunning || state.ReceivingPackets;
            var onStage = state.ReceivingPackets && state.Tower != null && state.Tower.Kind != TowerStatusKind.NotInClubStage;
            var row = WebPortRow(state) ?? SignInRow(state) ?? TelemetryRow(state) ?? TowerRow(state) ?? GameRow(gameRunning, onStage)
                      ?? StageRow(state);
            return new AppStatus(state, row, RaceNetLine(state), TelemetryLine(state),
                gameRunning ? new ReadyLine("EA Sports WRC is running", ReadyMark.Fine) : new ReadyLine("Not running", ReadyMark.Waiting),
                StageLine(state, onStage));
        }

        private static StatusRow? WebPortRow(AppState state) => !state.WebPortTaken ? null : new StatusRow(
            $"Another program is serving on port {state.WebPort}",
            "If SimHub is running, update the WRC rival tower plugin there or switch it off. The app starts by itself when the port is free.",
            StatusTone.Problem);

        private static StatusRow? SignInRow(AppState state)
        {
            // Until the app takes charge, the sign-in it has not checked yet shows as being checked.
            if (state.Starting)
                return new StatusRow("Checking RaceNet sign-in", "Checking the sign-in with RaceNet.", StatusTone.Idle);
            switch (state.SignInPhase)
            {
                case SignInPhase.SignedOut:
                    return new StatusRow("Not signed in", "Sign in with your EA account to see your rivals.", StatusTone.Problem, StatusButton.SignIn);
                case SignInPhase.NeedsSignIn:
                    return new StatusRow("Sign in again", Reason(state.SignInLine), StatusTone.Problem, StatusButton.SignIn);
                case SignInPhase.Checking:
                    return new StatusRow("Checking RaceNet sign-in", "Checking the sign-in with RaceNet.", StatusTone.Idle);
                case SignInPhase.RenewingSilently:
                    return new StatusRow("Renewing RaceNet sign-in", "The RaceNet sign-in ran out. Renewing it out of sight.", StatusTone.Idle);
                case SignInPhase.WaitingForWindow:
                    return new StatusRow("Signing in to RaceNet", "Sign in with your EA account in the window that opened.", StatusTone.Idle);
                default:
                    return null;
            }
        }

        /// <summary>The reason from the session's line, as the plugin gives it, without the line's own lead.</summary>
        private static string Reason(string line)
        {
            if (!line.StartsWith(SignInText.SignInAgainPrefix, System.StringComparison.Ordinal))
                return line;
            var reason = line.Substring(SignInText.SignInAgainPrefix.Length);
            return reason.Length == 0 ? reason : char.ToUpperInvariant(reason[0]) + reason.Substring(1);
        }

        private static StatusRow? TelemetryRow(AppState state)
        {
            StatusRow? row;
            switch (state.Telemetry)
            {
                case GameTelemetryState.FolderMissing:
                    row = new StatusRow("Start the game once",
                        "The game makes its telemetry folder on its first start. Then come back here.", StatusTone.Problem);
                    break;
                case GameTelemetryState.ConfigDamaged:
                    row = new StatusRow("The game's telemetry config is damaged",
                        "The app changed nothing. Fix or delete config.json in the game's telemetry folder.", StatusTone.Problem);
                    break;
                case GameTelemetryState.NotSwitchedOn:
                    row = new StatusRow("Telemetry is not switched on",
                        "The game does not send its stage data to the app yet. One click adds it to the game's config.",
                        StatusTone.Problem, StatusButton.SwitchTelemetryOn);
                    break;
                case GameTelemetryState.PortTaken:
                    row = PortTakenRow(state);
                    break;
                case GameTelemetryState.InPlace when state.TelemetryPortBlocked:
                    row = PortTakenRow(state);
                    break;
                case GameTelemetryState.InPlace when state.RestartNeeded:
                    row = new StatusRow("Restart the game to switch telemetry on", "The game reads its config only when it starts.", StatusTone.Problem);
                    break;
                default:
                    row = null;
                    break;
            }
            return row != null && state.ConfigWriteFailed
                ? new StatusRow(row.Headline, ConfigWriteFailedLine, row.Tone, row.Button)
                : row;
        }

        private static StatusRow PortTakenRow(AppState state) => new StatusRow(
            $"Another program uses port {state.TelemetryPort}", "One click moves the app's telemetry to a free port.",
            StatusTone.Problem, StatusButton.MoveTelemetryToFreePort);

        private static StatusRow? TowerRow(AppState state)
        {
            if (!state.TowerOn)
                return new StatusRow("The tower is switched off", "Tick Tower on to show it again.", StatusTone.Idle);
            if (state.TestTowerShowing)
                return new StatusRow("Showing the test tower", "A made-up stage plays on the browser source.", StatusTone.Live);
            return null;
        }

        private static StatusRow? GameRow(bool gameRunning, bool onStage)
        {
            if (!gameRunning)
                return new StatusRow("Waiting for the game", "Start EA Sports WRC.", StatusTone.Idle);
            if (!onStage)
                return new StatusRow("Waiting for a stage", "The tower appears when a club rally stage or a Time Trial starts.", StatusTone.Idle);
            return null;
        }

        /// <summary>On a stage: the headline from what the tower does, and Host's status line under it.</summary>
        private static StatusRow StageRow(AppState state)
        {
            var tower = state.Tower!;
            string headline;
            switch (tower.Kind)
            {
                case TowerStatusKind.Matched:
                    headline = tower.Rivals.Count > 0 ? "Showing the tower" : "Picking rivals";
                    break;
                case TowerStatusKind.Ambiguous:
                    headline = "More than one club fits this stage";
                    break;
                case TowerStatusKind.NoOpenStageOnRoute:
                    headline = "No matching club rally";
                    break;
                case TowerStatusKind.Retired:
                    headline = "Run ended early";
                    break;
                case TowerStatusKind.RaceNetError:
                    headline = "RaceNet error";
                    break;
                case TowerStatusKind.SignInNeeded:
                    headline = "Not signed in";
                    break;
                default:
                    headline = "No rivals on this stage";
                    break;
            }
            return new StatusRow(headline, state.HostStatusLine, state.HostStatusTone);
        }

        private static ReadyLine RaceNetLine(AppState state)
        {
            if (state.Starting)
                return new ReadyLine("Checking the sign-in", ReadyMark.Waiting);
            switch (state.SignInPhase)
            {
                case SignInPhase.SignedIn:
                    return state.AccountName == null
                        ? new ReadyLine("Signed in", ReadyMark.Fine)
                        : new ReadyLine("Signed in as " + state.AccountName, ReadyMark.Fine, state.AccountName);
                case SignInPhase.NeedsSignIn:
                    return new ReadyLine("Sign in again", ReadyMark.NeedsAttention);
                case SignInPhase.Checking:
                    return new ReadyLine("Checking the sign-in", ReadyMark.Waiting);
                case SignInPhase.RenewingSilently:
                    return new ReadyLine("Renewing the sign-in", ReadyMark.Waiting);
                case SignInPhase.WaitingForWindow:
                    return new ReadyLine("Signing in", ReadyMark.Waiting);
                case SignInPhase.Retrying:
                    return new ReadyLine("Signed in, retrying renewal", ReadyMark.Waiting);
                default:
                    return new ReadyLine("Not signed in", ReadyMark.NeedsAttention);
            }
        }

        private static ReadyLine TelemetryLine(AppState state)
        {
            var portTaken = new ReadyLine($"Port {state.TelemetryPort} is used by another program", ReadyMark.NeedsAttention);
            switch (state.Telemetry)
            {
                case GameTelemetryState.FolderMissing:
                    return new ReadyLine("Start the game once", ReadyMark.NeedsAttention);
                case GameTelemetryState.ConfigDamaged:
                    return new ReadyLine("Config file is damaged", ReadyMark.NeedsAttention);
                case GameTelemetryState.NotSwitchedOn:
                    return new ReadyLine("Not switched on", ReadyMark.NeedsAttention);
                case GameTelemetryState.PortTaken:
                    return portTaken;
                case GameTelemetryState.InPlace when state.TelemetryPortBlocked:
                    return portTaken;
                case GameTelemetryState.InPlace when state.RestartNeeded:
                    return new ReadyLine("Restart the game to switch it on", ReadyMark.NeedsAttention);
                case GameTelemetryState.InPlace:
                    return new ReadyLine($"Switched on, port {state.TelemetryPort}",
                        state.ConfigWriteFailed ? ReadyMark.NeedsAttention : ReadyMark.Fine);
                default:
                    return new ReadyLine("Not switched on", ReadyMark.Waiting);
            }
        }

        private static ReadyLine StageLine(AppState state, bool onStage)
        {
            var tower = state.Tower;
            if (onStage && tower?.Match != null)
                return new ReadyLine(StatusLine.Where(tower.Match), ReadyMark.Fine);
            if (onStage && tower?.TimeTrial != null)
                return new ReadyLine(StatusLine.Where(tower.TimeTrial), ReadyMark.Fine);
            return new ReadyLine("No stage yet", ReadyMark.Waiting);
        }
    }
}
