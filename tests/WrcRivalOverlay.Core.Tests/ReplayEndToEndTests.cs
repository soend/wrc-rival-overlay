using System.Globalization;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Replay;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>
/// The replay host's whole pipeline in-process: the Scandia recording and fixtures through the tower and the web
/// server, read back over HTTP from <c>/events</c> as the page reads it. SS1 and SS2 play at high speed, and the
/// streamed JSON at every split is checked against <see cref="ScandiaExpected"/>, which works the gaps out from the
/// fixture files without the core. SS2 also covers the rivals fetched after SS1's finish.
/// </summary>
public class ReplayEndToEndTests
{
    private static readonly string Scandia = Path.Combine(Fixtures.RepoRoot, "fixtures", "rally-scandia-2026-10");

    [Fact]
    public void A_port_already_in_use_stops_the_replay_with_the_reason()
    {
        var options = new ReplayOptions(Path.Combine(Scandia, "recording", "samples.csv.gz"), Path.Combine(Scandia, "racenet")) { Port = 0 };
        using var first = ReplaySession.Start(options);

        var e = Assert.Throws<IOException>(() => ReplaySession.Start(options with { Port = first.Port }));

        Assert.StartsWith($"The overlay page could not be served on port {first.Port}: ", e.Message);
    }

    [Fact]
    public async Task SS1_and_SS2_stream_the_gaps_worked_out_from_the_fixtures()
    {
        var options = new ReplayOptions(Path.Combine(Scandia, "recording", "samples.csv.gz"), Path.Combine(Scandia, "racenet"))
        {
            Port = 0,
            Speed = 400,
            FromStage = 1,
        };
        using var replay = ReplaySession.Start(options);
        using var http = new HttpClient();
        using var events = await EventStreamReader.OpenAsync(http, new Uri($"http://127.0.0.1:{replay.Port}/events"));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var playing = replay.PlayAsync(stop.Token);

        // Read until SS2 has finished and its result hold is over.
        var states = new List<JObject>();
        var finishedSS2 = false;
        while (true)
        {
            var state = JObject.Parse(await events.NextStateAsync(TimeSpan.FromSeconds(10)));
            states.Add(state);
            if ((string?)state["phase"] == "finished" && (string?)state["stage"]!["label"] == ScandiaExpected.Labels[1])
                finishedSS2 = true;
            else if (finishedSS2 && (string?)state["phase"] == "hidden")
                break;
        }
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => playing);

        Assert.Equal("hidden", (string?)states[0]["phase"]);
        foreach (var stage in new[] { 1, 2 })
        {
            var expected = new ScandiaExpected(stage);
            for (var k = 0; k <= expected.SplitsTotal; k++)
            {
                var shown = states.Last(s => (string?)s["stage"]?["label"] == ScandiaExpected.Labels[stage - 1] && (int?)s["stage"]!["splitsDone"] == k);
                Assert.Equal(k == 0 ? "before-first-split" : k == expected.SplitsTotal ? "finished" : "running", (string?)shown["phase"]);
                Assert.Equal("live", (string?)shown["source"]);
                Assert.Equal(expected.SplitsTotal, (int)shown["stage"]!["splitsTotal"]!);
                Assert.Equal(expected.Rows(k), Describe((JArray)shown["rows"]!));
                Assert.Equal(expected.PositionLine(k), PositionLine(shown["positionLine"]));
            }
        }
    }

    /// <summary>The rows in the format <see cref="RivalTowerScandiaTests.Describe"/> uses, read from the JSON.</summary>
    private static string[] Describe(JArray rows) =>
        rows.Select(r => (bool)r["isDriver"]!
            ? $"P{r["position"]} {r["name"]} {Number(r["stageTimeMs"]) ?? "-"}"
            : $"P{r["position"]} {r["name"]} {Number(r["stageGapMs"]) ?? "-"} {Number(r["overallGapMs"])}").ToArray();

    private static string PositionLine(JToken? line) =>
        line == null || line.Type == JTokenType.Null ? "none" : $"P{line["position"]} from {Number(line["goingIn"]) ?? "-"}";

    private static string? Number(JToken? token) => token == null || token.Type == JTokenType.Null ? null : ((long)token).ToString(CultureInfo.InvariantCulture);
}
