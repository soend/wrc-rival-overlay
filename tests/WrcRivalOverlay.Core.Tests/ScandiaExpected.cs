using System.Globalization;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>
/// What the tower should show on a stage, read straight from the fixture JSON by the spec's rules, without the
/// core's parsers, picks or gap code. The Driver's split durations are the Driver's own RaceNet sectorTimes,
/// which the fixtures README says equal the recording's.
/// </summary>
internal sealed class ScandiaExpected
{
    public static readonly string[] Labels =
        { "SS1 Tovsli", "SS2 Ljosdalstjønn", "SS3 Russvatn", "SS4 Dagtrolltjønn", "SS5 Fyresvatn", "SS6 Bergsøytjønn" };

    private readonly int _stage;
    private readonly List<JObject> _goingIn;
    private readonly int _driverPlace;
    private readonly long _driverGoingIn;
    private readonly List<JObject> _rivals;
    private readonly long[] _driverSplits;
    private readonly long _driverStageTime;
    private readonly List<(string? Id, long Total)> _standingsAfter;

    public ScandiaExpected(int stage)
    {
        _stage = stage;
        var stageBoard = Entries($"ss{stage}-board-stage.json");
        _driverSplits = SectorTimes(stage, Fixtures.DriverId);
        _driverStageTime = BoardTime(stageBoard.Single(e => Id(e) == Fixtures.DriverId)["time"]!);
        _standingsAfter = Entries($"ss{stage}-board-overall.json").Where(e => Id(e) != Fixtures.DriverId)
            .Select(e => (Id(e), BoardTime(e["timeAccumulated"]!))).ToList();
        var onStage = stageBoard.Select(Id).ToHashSet();

        if (stage == 1)
        {
            _goingIn = new List<JObject>();
            _rivals = stageBoard.Where(e => Id(e) != Fixtures.DriverId).OrderBy(e => BoardTime(e["time"]!)).Take(4).ToList();
            return;
        }
        _goingIn = Entries($"ss{stage - 1}-board-overall.json");
        var d = _goingIn.FindIndex(e => Id(e) == Fixtures.DriverId);
        _driverPlace = d + 1;
        _driverGoingIn = BoardTime(_goingIn[d]["timeAccumulated"]!);
        var ahead = _goingIn.Take(d).Reverse().Where(e => onStage.Contains(Id(e))).Take(2).Reverse();
        var behind = _goingIn.Skip(d + 1).Where(e => onStage.Contains(Id(e))).Take(2);
        _rivals = ahead.Concat(behind).ToList();
    }

    public int SplitsTotal => _driverSplits.Length;

    private long DriverAt(int k) => k == SplitsTotal ? _driverStageTime : _driverSplits.Take(k).Sum();

    private long GoingInOf(JObject rival) => _stage == 1 ? 0 : BoardTime(rival["timeAccumulated"]!);

    private long? StageGap(JObject rival, int k) => k == 0 ? null : DriverAt(k) - SectorTimes(_stage, Id(rival)!).Take(k).Sum();

    private long OverallGap(JObject rival, int k) => _driverGoingIn - GoingInOf(rival) + (StageGap(rival, k) ?? 0);


    public string[] Rows(int k)
    {
        var shown = _rivals;
        var places = _stage == 1
            ? Enumerable.Range(1, shown.Count + 1).ToList()
            : shown.Select(r => _goingIn.FindIndex(e => Id(e) == Id(r)) + 1).Append(_driverPlace).OrderBy(p => p).ToList();
        var rows = shown.Select(r => (Overall: OverallGap(r, k), Text: (Func<int, string>)(p =>
                $"P{p} {r["displayName"]} {StageGap(r, k)?.ToString(CultureInfo.InvariantCulture) ?? "-"} {OverallGap(r, k)}")))
            .Append((Overall: 0L, Text: p => $"P{p} Driver {(k == 0 ? "-" : DriverAt(k).ToString(CultureInfo.InvariantCulture))}"))
            .OrderByDescending(r => r.Overall)
            .ToList();
        return rows.Select((r, i) => r.Text(places[i])).ToArray();
    }

    public string PositionLine(int k)
    {
        var goingIn = _stage == 1 ? "-" : _driverPlace.ToString(CultureInfo.InvariantCulture);
        if (k == 0)
            return _stage == 1 ? "none" : $"P{_driverPlace} from {goingIn}";
        // Each rival's stage time scaled by the Driver's pace against them so far. The median of those.
        var stageBoard = Entries($"ss{_stage}-board-stage.json");
        var scaled = _rivals.Select(r =>
        {
            var rivalTime = BoardTime(stageBoard.Single(e => Id(e) == Id(r))["time"]!);
            var rivalSoFar = k == SplitsTotal ? rivalTime : SectorTimes(_stage, Id(r)!).Take(k).Sum();
            return (double)rivalTime * DriverAt(k) / rivalSoFar;
        }).OrderBy(p => p).ToList();
        var median = scaled.Count % 2 == 1 ? scaled[scaled.Count / 2] : (scaled[scaled.Count / 2 - 1] + scaled[scaled.Count / 2]) / 2;
        var projected = (long)Math.Round(median, MidpointRounding.AwayFromZero);
        // Rivals count as the tower places them: ahead when the overall gap is positive, or level and ahead going in.
        var rivalIds = _rivals.Select(Id).ToHashSet();
        var rivalsAhead = _rivals.Count(r => OverallGap(r, k) > 0
            || OverallGap(r, k) == 0 && (_stage == 1 || _goingIn.FindIndex(e => Id(e) == Id(r)) + 1 < _driverPlace));
        var othersAhead = _standingsAfter.Count(e => !rivalIds.Contains(e.Id) && e.Total < _driverGoingIn + projected);
        var position = 1 + rivalsAhead + othersAhead;
        return $"P{position} from {goingIn}";
    }

    private static List<JObject> Entries(string file) =>
        ((JArray)JObject.Parse(Fixtures.Read(file))["entries"]!).Cast<JObject>().Where(e => Id(e) != null).ToList();

    private static string? Id(JObject entry) => (string?)entry["wrcPlayerId"];

    private static long[] SectorTimes(int stage, string id) =>
        JObject.Parse(Fixtures.Read($"ss{stage}-splits-{id}.json"))["data"]!["player"]!["performanceAnalysisMetadata"]!["sectorTimes"]!
            .Select(t => ((string)t!).Split(':').Select(int.Parse).ToArray())
            .Select(p => p[0] * 60_000L + p[1] * 1_000L + p[2])
            .ToArray();

    /// <summary>"00:08:58.7570000" or "00:37:23" to milliseconds.</summary>
    private static long BoardTime(JToken token) =>
        (long)Math.Round(TimeSpan.Parse((string)token!, CultureInfo.InvariantCulture).TotalMilliseconds);
}
