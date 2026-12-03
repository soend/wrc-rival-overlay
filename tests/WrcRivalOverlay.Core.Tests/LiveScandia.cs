using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Replay;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>
/// Makes the fake transport show Rally Scandia as it was while the Driver drove it, through the replay host's
/// <see cref="LiveFixtures"/>: the rally open and the Driver off the boards of stage n onwards.
/// </summary>
internal static class LiveScandia
{
    public const string ClubId = "10002";
    public const string RallyId = "eventScandia";
    public const int VehicleClass = 21;

    public static readonly string[] Leaderboards =
        { "scandiaSS1", "scandiaSS2", "scandiaSS3", "scandiaSS4", "scandiaSS5", "scandiaSS6" };

    public static readonly int[] Routes = { 89, 95, 88, 96, 87, 98 };

    public static readonly string[] RouteNames = { "Tovsli", "Ljosdalstjønn", "Russvatn", "Dagtrolltjønn", "Fyresvatn", "Bergsøytjønn" };

    /// <summary>Sets up the responses seen when stage <paramref name="stage"/> (1 to 6) starts.</summary>
    public static void Before(FakeTransport transport, int stage, Action<JObject>? editScandia = null)
    {
        LiveFixtures.Apply(transport.Fixtures, stage);
        if (editScandia == null)
            return;
        var club = JObject.Parse(transport.Bodies[Paths.Club]);
        editScandia(Scandia(club));
        transport.Bodies[Paths.Club] = club.ToString();
    }

    public static JObject Scandia(JObject club) =>
        (JObject)club["currentChampionship"]!["events"]!.Single(e => (string?)e["id"] == RallyId);

    public static string WithoutDriver(string boardJson) => LiveFixtures.WithoutDriver(boardJson);
}
