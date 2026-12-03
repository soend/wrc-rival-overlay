using System.Collections.Generic;
using WrcRivalOverlay.Core.Stages;
using WrcRivalOverlay.Core.Tower;

namespace WrcRivalOverlay.Plugin.Logic
{
    /// <summary>The colour of the status banner on the settings screen, so the state reads at a glance.</summary>
    public enum StatusTone
    {
        /// <summary>Nothing to do: no stage the tower follows, no rivals yet, the run ended, or the tower is switched off.</summary>
        Idle,

        /// <summary>The tower is on stream, with rivals or as the test tower, and switched on.</summary>
        Live,

        /// <summary>Something needs the Driver: the port, sign-in, a club to pin, or RaceNet.</summary>
        Problem,
    }

    /// <summary>The status line on the settings screen and the colour of its banner, worked out together.</summary>
    public sealed class StatusLine
    {
        private StatusLine(string text, StatusTone tone)
        {
            Text = text;
            Tone = tone;
        }

        public string Text { get; }

        public StatusTone Tone { get; }

        /// <summary>The line for everything it reports on.</summary>
        /// <param name="tower">What the tower is doing.</param>
        /// <param name="serverError">Why the overlay page is not served, or null when it is.</param>
        /// <param name="testTower">Whether the test tower is showing instead of the live one.</param>
        /// <param name="towerOn">The "Tower on" switch, which covers the test tower too.</param>
        public static StatusLine Of(TowerStatus tower, string? serverError = null, bool testTower = false, bool towerOn = true)
        {
            var parts = new List<string>();
            if (serverError != null)
                parts.Add(serverError.TrimEnd('.') + ".");
            if (!towerOn)
                parts.Add(testTower ? "The tower is switched off, test tower included." : "The tower is switched off.");
            else if (testTower)
                parts.Add("Showing the test tower.");
            parts.Add(Describe(tower));
            return new StatusLine(string.Join(" ", parts), ToneOf(tower, serverError != null, testTower, towerOn));
        }

        /// <summary>The club, rally and stage, such as "Club 02, Rally Scandia, SS2 Metsalaane".</summary>
        public static string Where(StageMatch match) => $"{match.ClubName}, {match.Rally.Location}, {match.Label}";

        /// <summary>The route, surface and board, such as "Time Trial, Bergsøytjønn, dry", with ", all players" against everyone.</summary>
        public static string Where(TimeTrialRoute route) =>
            $"Time Trial, {route.RouteName ?? "route " + route.RouteId}, {(route.Wet ? "wet" : "dry")}{(route.Everyone ? ", all players" : "")}";

        private static string Describe(TowerStatus status)
        {
            var match = status.Match != null ? Where(status.Match) : status.TimeTrial != null ? Where(status.TimeTrial) : null;
            string text;
            switch (status.Kind)
            {
                case TowerStatusKind.Matched:
                    text = status.Rivals.Count == 0
                        ? $"{match}. Picking rivals."
                        : $"{match}. Rivals: {string.Join(", ", status.Rivals)}.";
                    break;
                case TowerStatusKind.SignInNeeded:
                    text = "Sign-in needed. Use Sign in to RaceNet below.";
                    break;
                case TowerStatusKind.NoOpenStageOnRoute:
                    text = "No open club rally has a stage you have not driven on this route with this car class.";
                    break;
                case TowerStatusKind.Ambiguous:
                    text = "More than one open club rally fits this stage. Pin a club to choose.";
                    break;
                case TowerStatusKind.NoFinishersYet:
                    text = $"{match}. No driver has finished this stage yet, so there are no rivals.";
                    break;
                case TowerStatusKind.NoFriendTimes:
                    text = $"{match}. No friend has a time on this stage with this car class and surface, so there are no rivals.";
                    break;
                case TowerStatusKind.NoTimeTrialTimes:
                    text = $"{match}. Nobody has a time on this stage with this car class and surface, so there are no rivals.";
                    break;
                case TowerStatusKind.RaceNetError:
                    text = "RaceNet error: " + (status.Error ?? "no details") + ".";
                    return match == null ? text : $"{match}. {text}";
                case TowerStatusKind.Retired:
                    text = $"{match}. The run ended early, so the tower is hidden until the next stage.";
                    break;
                default:
                    text = "The game is not in a club rally stage or a Time Trial.";
                    break;
            }
            return status.Error == null ? text : $"{text} Last RaceNet error: {status.Error}.";
        }

        private static StatusTone ToneOf(TowerStatus status, bool serverFailed, bool testTower, bool towerOn)
        {
            if (serverFailed)
                return StatusTone.Problem;
            if (testTower)
                return towerOn ? StatusTone.Live : StatusTone.Idle;
            switch (status.Kind)
            {
                case TowerStatusKind.SignInNeeded:
                case TowerStatusKind.NoOpenStageOnRoute:
                case TowerStatusKind.Ambiguous:
                case TowerStatusKind.RaceNetError:
                    return StatusTone.Problem;
                case TowerStatusKind.Matched when status.Rivals.Count > 0 && towerOn:
                    return StatusTone.Live;
                default:
                    return StatusTone.Idle;
            }
        }
    }
}
