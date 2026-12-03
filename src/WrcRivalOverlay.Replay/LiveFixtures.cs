using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Replay;

/// <summary>The rally a fixtures folder was saved for, as <see cref="LiveFixtures.Apply"/> found it.</summary>
public sealed record FixtureRally(string ClubId, string RallyId, IReadOnlyList<string> Leaderboards, string? DriverName);

/// <summary>
/// Makes saved fixtures answer as RaceNet did while the Driver drove the rally. Fixtures are saved after the rally
/// closes, so the rally's status is closed and every board lists the Driver, and stage identification would find
/// nothing. This opens the rally and takes the Driver off the boards of the chosen stage onwards. Clubs in the
/// memberships list that weren't saved answer with an empty championship, so they hold no stages and don't fail.
/// </summary>
public static partial class LiveFixtures
{
    private const string MembershipsPath = "wrc2023clubs/memberships/active?take=20&skip=0&includeChampionship=true";

    /// <summary>
    /// True when the folder holds no club at all, as a Time Trial fixtures folder does. Its friends board is used as
    /// saved, since it is not tied to a rally that has since closed.
    /// </summary>
    public static bool IsTimeTrialOnly(FixtureTransport transport) => !transport.Manifest.Keys.Any(p => ClubPath().IsMatch(p));

    /// <summary>Sets <paramref name="transport"/>'s overrides for stage <paramref name="fromStage"/>, counting from 1.</summary>
    public static FixtureRally Apply(FixtureTransport transport, int fromStage)
    {
        var boards = transport.Manifest.Keys.Select(p => (Path: p, Match: BoardPath().Match(p))).Where(b => b.Match.Success)
            .Select(b => (b.Path, Leaderboard: b.Match.Groups[2].Value)).ToList();
        var saved = boards.Select(b => b.Leaderboard).ToHashSet();

        var rallies = new List<(string ClubPath, JObject Club, JObject Rally)>();
        foreach (var (path, file) in transport.Manifest)
        {
            if (!ClubPath().IsMatch(path))
                continue;
            var club = JObject.Parse(transport.Read(file));
            var events = club["currentChampionship"]?["events"] as JArray ?? new JArray();
            foreach (var rally in events.OfType<JObject>())
            {
                var stages = rally["stages"] as JArray ?? new JArray();
                if (stages.Count > 0 && stages.All(s => saved.Contains((string?)s["leaderboardID"] ?? "")))
                    rallies.Add((path, club, rally));
            }
        }
        if (rallies.Count != 1)
            throw new InvalidDataException($"The fixtures in {transport.Folder} should hold the boards of one rally, but {rallies.Count} rallies have them all.");

        var (clubPath, savedClub, savedRally) = rallies[0];
        var leaderboards = ((JArray)savedRally["stages"]!).Select(s => (string)s["leaderboardID"]!).ToList();
        if (fromStage < 1 || fromStage > leaderboards.Count)
            throw new ArgumentOutOfRangeException(nameof(fromStage), fromStage, $"The rally has stages 1 to {leaderboards.Count}.");

        savedRally["status"] = 1;
        transport.Overrides[clubPath] = savedClub.ToString();

        var hidden = leaderboards.Skip(fromStage - 1).ToHashSet();
        string? driverName = null;
        foreach (var (path, leaderboard) in boards)
        {
            var body = transport.Read(transport.Manifest[path]);
            driverName ??= DriverEntries(JObject.Parse(body)).Select(e => (string?)e["displayName"]).FirstOrDefault();
            if (hidden.Contains(leaderboard))
                transport.Overrides[path] = WithoutDriver(body);
        }

        if (transport.Manifest.TryGetValue(MembershipsPath, out var membershipsFile))
        {
            var memberships = JObject.Parse(transport.Read(membershipsFile))["activeMemberships"] as JArray ?? new JArray();
            foreach (var clubId in memberships.Select(m => (string?)m["clubID"]).OfType<string>())
            {
                var path = $"wrc2023clubs/{clubId}?includeChampionship=true";
                if (!transport.Manifest.ContainsKey(path))
                    transport.Overrides[path] = EmptyClub(clubId);
            }
        }

        return new FixtureRally((string)savedClub["clubID"]!, (string)savedRally["id"]!, leaderboards, driverName);
    }

    /// <summary>A board as it was before the Driver's result was on it.</summary>
    public static string WithoutDriver(string boardJson)
    {
        var board = JObject.Parse(boardJson);
        foreach (var entry in DriverEntries(board).ToList())
            entry.Remove();
        board["isPlayerInLeaderboard"] = false;
        return board.ToString();
    }

    public static string EmptyClub(string clubId) =>
        new JObject
        {
            ["clubID"] = clubId,
            ["clubName"] = "Club " + clubId,
            ["currentChampionship"] = new JObject { ["events"] = new JArray() },
        }.ToString();

    private static IEnumerable<JToken> DriverEntries(JObject board) =>
        (board["entries"] as JArray ?? new JArray()).Where(e => (bool?)e["playerEntry"] == true);

    [GeneratedRegex(@"^wrc2023clubs/(\d+)\?includeChampionship=true$")]
    private static partial Regex ClubPath();

    [GeneratedRegex(@"^wrc2023clubs/(\d+)/leaderboard/([^?]+)\?")]
    private static partial Regex BoardPath();
}
