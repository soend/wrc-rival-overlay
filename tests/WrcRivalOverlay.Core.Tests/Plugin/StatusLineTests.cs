using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Stages;
using WrcRivalOverlay.Core.Tower;
using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

public class StatusLineTests
{
    private static readonly StageMatch Match = new("10002", "Club 02",
        new ClubRally("r", "Rally Scandia", RallyStatus.Open, 21, new[]
        {
            new RallyStage("a", 89, "Bergsøytjønn"),
            new RallyStage("b", 95, "Ålgsjø"),
        }), 1);

    private static string Describe(TowerStatus status) => StatusLine.Of(status).Text;

    private static StatusTone ToneOf(TowerStatus status, bool serverFailed, bool testTower, bool towerOn) =>
        StatusLine.Of(status, serverFailed ? "The port is taken" : null, testTower, towerOn).Tone;

    [Fact]
    public void A_match_names_club_rally_stage_and_rivals()
    {
        Assert.Equal("Club 02, Rally Scandia, SS2 Ålgsjø. Rivals: Rival12, Rival23.",
            Describe(new TowerStatus(TowerStatusKind.Matched, Match, new[] { "Rival12", "Rival23" })));
        Assert.Equal("Club 02, Rally Scandia, SS2 Ålgsjø. Picking rivals.",
            Describe(new TowerStatus(TowerStatusKind.Matched, Match)));
    }

    [Fact]
    public void A_RaceNet_error_comes_with_the_match_when_there_is_one()
    {
        Assert.Equal("Club 02, Rally Scandia, SS2 Ålgsjø. RaceNet error: RaceNet answered 500.",
            Describe(new TowerStatus(TowerStatusKind.RaceNetError, Match, error: "RaceNet answered 500")));
        Assert.Equal("RaceNet error: no details.", Describe(new TowerStatus(TowerStatusKind.RaceNetError)));
        Assert.Equal("Club 02, Rally Scandia, SS2 Ålgsjø. Picking rivals. Last RaceNet error: timed out.",
            Describe(new TowerStatus(TowerStatusKind.Matched, Match, error: "timed out")));
    }

    [Theory]
    [InlineData(TowerStatusKind.NotInClubStage, "The game is not in a club rally stage or a Time Trial.")]
    [InlineData(TowerStatusKind.SignInNeeded, "Sign-in needed. Use Sign in to RaceNet below.")]
    [InlineData(TowerStatusKind.NoOpenStageOnRoute, "No open club rally has a stage you have not driven on this route with this car class.")]
    [InlineData(TowerStatusKind.Ambiguous, "More than one open club rally fits this stage. Pin a club to choose.")]
    public void Each_reason_without_a_match_has_its_line(TowerStatusKind kind, string line)
    {
        Assert.Equal(line, Describe(new TowerStatus(kind)));
    }

    [Fact]
    public void No_finishers_and_a_retirement_name_the_stage()
    {
        Assert.Equal("Club 02, Rally Scandia, SS2 Ålgsjø. No driver has finished this stage yet, so there are no rivals.",
            Describe(new TowerStatus(TowerStatusKind.NoFinishersYet, Match)));
        Assert.Equal("Club 02, Rally Scandia, SS2 Ålgsjø. The run ended early, so the tower is hidden until the next stage.",
            Describe(new TowerStatus(TowerStatusKind.Retired, Match)));
    }

    [Theory]
    [InlineData(TowerStatusKind.NotInClubStage, StatusTone.Idle)]
    [InlineData(TowerStatusKind.NoFinishersYet, StatusTone.Idle)]
    [InlineData(TowerStatusKind.Retired, StatusTone.Idle)]
    [InlineData(TowerStatusKind.SignInNeeded, StatusTone.Problem)]
    [InlineData(TowerStatusKind.NoOpenStageOnRoute, StatusTone.Problem)]
    [InlineData(TowerStatusKind.Ambiguous, StatusTone.Problem)]
    [InlineData(TowerStatusKind.RaceNetError, StatusTone.Problem)]
    public void Each_kind_has_a_banner_colour(TowerStatusKind kind, StatusTone tone)
    {
        Assert.Equal(tone, ToneOf(new TowerStatus(kind, Match), serverFailed: false, testTower: false, towerOn: true));
    }

    [Fact]
    public void A_match_is_live_only_with_rivals_and_the_tower_on()
    {
        var picking = new TowerStatus(TowerStatusKind.Matched, Match);
        var picked = new TowerStatus(TowerStatusKind.Matched, Match, new[] { "Rival12" });

        Assert.Equal(StatusTone.Idle, ToneOf(picking, false, false, true));
        Assert.Equal(StatusTone.Live, ToneOf(picked, false, false, true));
        Assert.Equal(StatusTone.Idle, ToneOf(picked, false, false, false));
    }

    [Fact]
    public void A_failed_port_outranks_everything_and_the_test_tower_is_live()
    {
        var picked = new TowerStatus(TowerStatusKind.Matched, Match, new[] { "Rival12" });

        Assert.Equal(StatusTone.Problem, ToneOf(picked, true, true, true));
        Assert.Equal(StatusTone.Live, ToneOf(new TowerStatus(TowerStatusKind.NotInClubStage), false, true, true));
        Assert.Equal(StatusTone.Idle, ToneOf(new TowerStatus(TowerStatusKind.NotInClubStage), false, true, false));
    }

    [Fact]
    public void The_port_and_the_switch_come_before_what_the_tower_says()
    {
        var picked = new TowerStatus(TowerStatusKind.Matched, Match, new[] { "Rival12" });

        Assert.Equal("Port 8889 is taken. The tower is switched off, test tower included. Club 02, Rally Scandia, SS2 Ålgsjø. Rivals: Rival12.",
            StatusLine.Of(picked, "Port 8889 is taken", testTower: true, towerOn: false).Text);
        Assert.Equal("Showing the test tower. Club 02, Rally Scandia, SS2 Ålgsjø. Rivals: Rival12.",
            StatusLine.Of(picked, testTower: true).Text);
    }

    [Fact]
    public void A_Time_Trial_names_the_route_the_surface_and_the_board()
    {
        var friends = new TimeTrialRoute(89, "Bergsøytjønn", wet: false, everyone: false);
        var everyone = new TimeTrialRoute(89, "Bergsøytjønn", wet: true, everyone: true);

        Assert.Equal("Time Trial, Bergsøytjønn, dry. Rivals: A, B.",
            Describe(new TowerStatus(TowerStatusKind.Matched, rivals: new[] { "A", "B" }, timeTrial: friends)));
        Assert.Equal("Time Trial, Bergsøytjønn, dry. No friend has a time on this stage with this car class and surface, so there are no rivals.",
            Describe(new TowerStatus(TowerStatusKind.NoFriendTimes, timeTrial: friends)));
        Assert.Equal("Time Trial, Bergsøytjønn, wet, all players. Nobody has a time on this stage with this car class and surface, so there are no rivals.",
            Describe(new TowerStatus(TowerStatusKind.NoTimeTrialTimes, timeTrial: everyone)));
        Assert.Equal("Time Trial, route 89, dry. Picking rivals.",
            Describe(new TowerStatus(TowerStatusKind.Matched, timeTrial: new TimeTrialRoute(89, null, false, false))));
        Assert.Equal(StatusTone.Live, ToneOf(new TowerStatus(TowerStatusKind.Matched, rivals: new[] { "A" }, timeTrial: friends), false, false, true));
        Assert.Equal(StatusTone.Idle, ToneOf(new TowerStatus(TowerStatusKind.NoFriendTimes, timeTrial: friends), false, false, true));
    }
}
