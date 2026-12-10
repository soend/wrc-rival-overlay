namespace WrcRivalOverlay.Host
{
    /// <summary>
    /// The settings' labels, help texts, choices and notes that the app's window shows in the plugin's words. The
    /// plugin's screen has the same texts as literals in <c>SettingsControl.xaml</c> and its code-behind, and a test
    /// checks that every text here is still there, so the two hosts cannot drift apart unnoticed. Only texts both hosts
    /// show belong here.
    /// </summary>
    public static class SettingsTexts
    {
        // The Tower tab.

        public const string RivalsPerSide = "Rivals per side";

        public const string RivalsPerSideHelp = "How many drivers the tower shows above and below you, 1 to 3.";

        public const string TowerOrder = "Tower order";

        public const string TowerOrderHelp =
            "Rally time sorts the rows by the gap in the rally. Stage time sorts them by the gap on this stage alone, and each driver keeps their own rally place. "
            + "Time Trial and the first stage of a rally look the same either way.";

        public const string RallyTime = "Rally time";

        public const string StageTime = "Stage time";

        public const string ClubQuestion = "Driving a club rally?";

        public const string ClubPrompt = "Pick your club.";

        public const string PinnedClub = "Pinned club";

        public const string PinnedClubHelp =
            "Only needed when two or more of your clubs run a rally on the same stage at the same time. Press Load my clubs, then pick the club you are racing in. "
            + "Leave it on Any of my clubs the rest of the time.";

        public const string NoPinnedClub = "Any of my clubs";

        public const string LoadMyClubs = "Load my clubs";

        public const string AskingForClubs = "Asking RaceNet for your clubs.";

        public const string NoActiveClubs = "RaceNet lists no active clubs for this account.";

        /// <summary>Followed by the reason.</summary>
        public const string ClubsFailedPrefix = "Could not load the clubs: ";

        /// <summary>
        /// The clubs line after a failed "Load my clubs": the prefix, the reason, and one full stop, whether or not the
        /// reason already ends with one.
        /// </summary>
        public static string ClubsFailed(string? reason)
        {
            var text = (reason ?? "").Trim().TrimEnd('.').TrimEnd();
            return ClubsFailedPrefix + (text.Length == 0 ? "no details" : text) + ".";
        }

        /// <summary>After the name of a club with no championship running.</summary>
        public const string NoChampionshipSuffix = ", no championship running";

        public const string ShowTestTower = "Show test tower";

        public const string ShowTestTowerHelp =
            "Plays a made-up stage on the browser source, so you can check the position and the look before a rally. It turns itself off when a real stage starts.";

        public const string TimeTrialTower = "Time Trial tower";

        public const string TimeTrialTowerHelp = "Shows the tower in Time Trial too, against the drivers nearest your own best time on the stage.";

        public const string TimeTrialQuestion = "Driving a Time Trial?";

        public const string TimeTrialPrompt = "Pick the surface and the rivals.";

        public const string TimeTrialSurface = "Time Trial surface";

        public const string TimeTrialSurfaceHelp =
            "Which Time Trial board to compare against, dry or wet. The game does not say which one you are driving, so set it here.";

        public const string Dry = "Dry";

        public const string Wet = "Wet";

        public const string TimeTrialRivals = "Time Trial rivals";

        public const string TimeTrialRivalsHelp =
            "Friends compares you with your RaceNet friends. All players compares you with everyone near your best time.";

        public const string Friends = "Friends";

        public const string AllPlayers = "All players";

        public const string TimeTrialNote =
            "In a Time Trial the rivals are the drivers nearest your own best time, among your RaceNet friends or among all players. "
            + "Against all players RaceNet sends the 20 around your best, so a run far faster or slower than that shows as a place or better, or a place or worse.";

        public const string ResultHold = "Result hold";

        public const string ResultHoldHelp = "How long the final result stays on screen after the finish, in seconds.";

        public const string AlwaysShow = "Always show";

        public const string AlwaysShowHelp =
            "Keeps the final result on screen until the next stage instead of hiding it after the result hold. "
            + "With Rally standings on, the standings take its place after the result hold.";

        public const string RallyStandings = "Rally standings";

        public const string RallyStandingsHelp =
            "Between club rally stages, shows the top of the rally standings in the tower's place, with your own row at the bottom if you are lower. "
            + "Before you have driven a stage it shows the first stage's times. Before the first stage of a session it needs a pinned club.";

        public const string StandingsRows = "Standings rows";

        public const string StandingsRowsHelp = "How many drivers from the top the standings show, 3 to 20.";

        // The Appearance tab.

        public const string Corner = "Corner";

        public const string CornerHelp = "Which corner of the 1920 by 1080 page the tower sits in.";

        public const string TopRight = "Top right";

        public const string TopLeft = "Top left";

        public const string BottomRight = "Bottom right";

        public const string BottomLeft = "Bottom left";

        public const string DistanceFromEdges = "Distance from edges, px";

        public const string DistanceFromEdgesHelp =
            "How far the tower sits from its corner, in pixels on the 1920 by 1080 page. The first box is the distance from the side, the second from the top or bottom.";

        public const string Size = "Size";

        public const string SizeHelp = "Scales the whole tower, 50% to 200%.";

        public const string AheadColour = "Ahead colour";

        public const string AheadColourHelp = "The colour for gaps where you are faster, and for places gained.";

        public const string BehindColour = "Behind colour";

        public const string BehindColourHelp = "The colour for gaps where you are slower, and for places lost.";

        public const string HighlightColour = "Highlight colour";

        public const string HighlightColourHelp = "The colour of your own row and the stage progress marks.";

        public const string PanelOpacity = "Panel opacity";

        public const string PanelOpacityHelp = "How solid the tower's background is. 100% is fully solid, 0% shows only the text.";

        public const string TitleText = "Title text";

        public const string TitleTextHelp =
            "The stage or rally name at the top. 100% is the normal size. Bigger text makes the rows and the tower bigger too.";

        public const string HeadingsText = "Headings text";

        public const string HeadingsTextHelp =
            "The line under the title: split progress or the standings line, and the column headings. 100% is the normal size. "
            + "Bigger text makes the rows and the tower bigger too.";

        public const string NamesText = "Names text";

        public const string NamesTextHelp = "Driver names in the rows. 100% is the normal size. Bigger text makes the rows and the tower bigger too.";

        public const string PositionsText = "Positions text";

        public const string PositionsTextHelp =
            "The place numbers in the white boxes. 100% is the normal size. Bigger text makes the rows and the tower bigger too.";

        public const string TimesText = "Times text";

        public const string TimesTextHelp = "Times and gaps in the rows. 100% is the normal size. Bigger text makes the rows and the tower bigger too.";

        public const string BottomLineText = "Bottom line text";

        public const string BottomLineTextHelp =
            "The line under the rows, such as Holding P4 in the rally, and messages shown in the tower's place. 100% is the normal size. "
            + "Bigger text makes the rows and the tower bigger too.";

        public const string ResetAppearance = "Reset appearance";

        // The More tab.

        public const string Port = "Port";

        public const string PortHelp =
            "The port in the browser source address. Change it only if another program already uses 8889, then update the address in Streamlabs.";

        public const string PortNote = "1024 to 65535. Changing it changes the browser source address.";

        public const string SaveRaceNetData = "Save RaceNet data";

        public const string SaveRaceNetDataHelp =
            "Saves every RaceNet answer, for making test data. After each club stage it also gets your split times from RaceNet and logs whether they match the game's.";

        public const string SaveRaceNetDataNote = "Holds real names. Anonymize it before committing any of it.";

        public const string OpenFolder = "Open folder";

        public const string AboutLinksStart = "Releases, help and the source code are on";

        public const string ProjectPageLink = "the project's GitHub page";

        public const string ProjectPage = "https://github.com/soend/wrc-rival-overlay";

        public const string AboutLinksMiddle = "To report a problem or ask for something, use";

        public const string IssuesLink = "the Issues page";

        public const string IssuesPage = "https://github.com/soend/wrc-rival-overlay/issues";

        public const string NotAffiliated =
            "This is a fan project. It is not made or endorsed by EA, Codemasters, the WRC or SimHub. "
            + "It uses RaceNet's web API the way the racenet.com site does, with your own sign-in, and can break whenever EA changes that API. "
            + "EA's terms don't cover tools like this, so use it at your own risk.";

        public const string LicenceStart = "Licensed under the";

        public const string MitLicenseLink = "MIT License";

        public const string MitLicensePage = "https://github.com/soend/wrc-rival-overlay/blob/main/LICENSE";

        public const string FontLicenceStart = "The overlay font is Titillium Web, under the";

        public const string FontLicenseLink = "SIL Open Font License";

        public const string FontLicensePage = "https://github.com/soend/wrc-rival-overlay/blob/main/src/WrcRivalOverlay.Core/Overlay/fonts/OFL.txt";
    }
}
