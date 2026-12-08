using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.Overlay;

namespace WrcRivalOverlay.Core.Tests;

public class OverlayStateTests
{
    /// <summary>The example in the spec's Overlay state section, copied as written.</summary>
    private const string SpecExample = """
        {
          "version": 1,
          "phase": "running",
          "source": "live",
          "stage": { "label": "SS2 Metsalaane", "splitsTotal": 8, "splitsDone": 3 },
          "rows": [
            { "position": 1, "name": "Rival12", "isDriver": false, "stageGapMs": 412, "overallGapMs": 2569 },
            { "position": 2, "name": "Driver", "isDriver": true, "stageTimeMs": 171204 },
            { "position": 3, "name": "Rival23", "isDriver": false, "stageGapMs": -1033, "overallGapMs": -2521 }
          ],
          "positionLine": { "position": 2, "goingIn": 2 },
          "splitSeq": 3,
          "appearance": {
            "corner": "top-right", "offsetX": 40, "offsetY": 40, "scale": 1.0,
            "aheadColor": "#3ddc84", "behindColor": "#ff5a4d", "highlightColor": "#f84800", "panelOpacity": 0.88,
            "textSizes": { "title": 1.0, "headings": 1.0, "names": 1.0, "positions": 1.0, "times": 1.0, "bottomLine": 1.0 }
          }
        }
        """;

    [Fact]
    public void A_running_state_serialises_to_the_spec_example()
    {
        var state = new OverlayState(
            OverlayPhase.Running,
            OverlaySource.Live,
            new OverlayStage("SS2 Metsalaane", splitsTotal: 8, splitsDone: 3),
            new[]
            {
                OverlayRow.Rival(1, "Rival12", stageGapMs: 412, overallGapMs: 2569),
                OverlayRow.Driver(2, "Driver", stageTimeMs: 171204),
                OverlayRow.Rival(3, "Rival23", stageGapMs: -1033, overallGapMs: -2521),
            },
            new OverlayPositionLine(2, goingIn: 2),
            splitSeq: 3,
            OverlayAppearance.Default);

        Assert.True(JToken.DeepEquals(JObject.Parse(SpecExample), JObject.Parse(state.ToJson())), state.ToJson());
    }

    [Fact]
    public void Blank_gaps_and_a_missing_time_are_written_as_null()
    {
        var state = new OverlayState(
            OverlayPhase.BeforeFirstSplit,
            OverlaySource.Live,
            new OverlayStage("SS1 Kaali", splitsTotal: 4, splitsDone: 0),
            new[]
            {
                OverlayRow.Driver(1, "Driver", stageTimeMs: null),
                OverlayRow.Rival(2, "Rival12", stageGapMs: null, overallGapMs: -1200),
            },
            new OverlayPositionLine(1, goingIn: null),
            splitSeq: 0,
            OverlayAppearance.Default);

        var json = JObject.Parse(state.ToJson());

        Assert.True(JToken.DeepEquals(
            JObject.Parse("""{ "position": 1, "name": "Driver", "isDriver": true, "stageTimeMs": null }"""),
            json["rows"]![0]));
        Assert.True(JToken.DeepEquals(
            JObject.Parse("""{ "position": 2, "name": "Rival12", "isDriver": false, "stageGapMs": null, "overallGapMs": -1200 }"""),
            json["rows"]![1]));
        Assert.True(JToken.DeepEquals(JObject.Parse("""{ "position": 1, "goingIn": null }"""), json["positionLine"]));
        Assert.Equal("before-first-split", (string?)json["phase"]);
    }

    [Fact]
    public void Stage_order_is_written_and_rally_order_is_left_out()
    {
        static OverlayState State(OverlayOrder order) => new(OverlayPhase.Running, OverlaySource.Live,
            new OverlayStage("SS2 Metsalaane", 8, 1), new[] { OverlayRow.Driver(1, "Driver", 60_000) }, null, 1,
            OverlayAppearance.Default, order: order);

        Assert.Equal("stage", (string?)JObject.Parse(State(OverlayOrder.Stage).ToJson())["order"]);
        Assert.Null(JObject.Parse(State(OverlayOrder.Rally).ToJson())["order"]);
    }

    [Fact]
    public void A_standings_state_carries_its_board_and_writes_the_leaders_gap_as_null()
    {
        var state = OverlayState.ShowStandings(OverlaySource.Live, new OverlayStage("Rally Scandia", 6, 2),
            new OverlayStandings(OverlayStandingsOf.Rally, new[]
            {
                new OverlayStandingsRow(1, "Rival12", false, 818_496, null),
                new OverlayStandingsRow(4, "Driver", true, 827_351, 8_855),
            }), OverlayAppearance.Default);

        var json = JObject.Parse(state.ToJson());

        Assert.Equal("standings", (string?)json["phase"]);
        Assert.Null(json["rows"]);
        Assert.True(JToken.DeepEquals(JObject.Parse("""
            {
              "of": "rally",
              "rows": [
                { "position": 1, "name": "Rival12", "isDriver": false, "timeMs": 818496, "gapMs": null },
                { "position": 4, "name": "Driver", "isDriver": true, "timeMs": 827351, "gapMs": 8855 }
              ]
            }
            """), json["standings"]), json.ToString());
    }

    [Fact]
    public void A_hidden_state_carries_only_its_phase_and_source()
    {
        var json = JObject.Parse(OverlayState.Hidden(OverlaySource.Test).ToJson());

        Assert.True(JToken.DeepEquals(
            JObject.Parse("""{ "version": 1, "phase": "hidden", "source": "test", "splitSeq": 0 }"""),
            json), json.ToString());
    }

    [Fact]
    public void A_notice_is_a_hidden_state_with_its_text_and_the_appearance()
    {
        var json = JObject.Parse(OverlayState.WithNotice(OverlaySource.Live, "Pin your club.", OverlayAppearance.Default, 2).ToJson());

        Assert.Equal("hidden", (string?)json["phase"]);
        Assert.Equal("Pin your club.", (string?)json["notice"]);
        Assert.Equal("top-right", (string?)json["appearance"]!["corner"]);
        Assert.Null(json["rows"]);
        Assert.Null(json["stage"]);
    }

    [Theory]
    [InlineData(OverlayCorner.TopLeft, "top-left")]
    [InlineData(OverlayCorner.TopRight, "top-right")]
    [InlineData(OverlayCorner.BottomLeft, "bottom-left")]
    [InlineData(OverlayCorner.BottomRight, "bottom-right")]
    public void Corners_are_written_as_the_page_reads_them(OverlayCorner corner, string expected)
    {
        var appearance = new OverlayAppearance(corner, 10, 20, 1.5, "#00ff00", "#ff0000", "#ffff00", 0.5);
        var state = new OverlayState(OverlayPhase.Running, OverlaySource.Live, new OverlayStage("SS1", 4, 1),
            Array.Empty<OverlayRow>(), null, 1, appearance);

        Assert.Equal(expected, (string?)JObject.Parse(state.ToJson())["appearance"]!["corner"]);
    }
}
