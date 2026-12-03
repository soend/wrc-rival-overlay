using WrcRivalOverlay.Core.Telemetry;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>
/// The Driver's November 2026 test recording on one Rally Japan stage, outside a club, so its game mode is forced to 7.
/// It holds two pauses, a restart from the pause menu, two time penalties and a retirement.
/// </summary>
public class TestEventsRecordingTests
{
    private static List<string> Derive()
    {
        var path = Path.Combine(Fixtures.RepoRoot, "fixtures", "test-events-2026-11", "samples.csv.gz");
        var deriver = new StageEventDeriver();
        var lines = new List<string>();
        foreach (var recorded in RecordingReader.ReadFile(path))
        {
            recorded.Sample.GameMode = TelemetrySample.ClubsMode;
            var events = new List<StageEvent>(deriver.Push(recorded.Sample));
            if (events.OfType<StageStarted>().Any())
                events.AddRange(deriver.SetSplitsTotal(4));
            lines.AddRange(events.Select(e => e switch
            {
                StageStarted s => $"started {s.RouteId}",
                SplitCrossed s => $"split {s.Split} {s.DurationMs}{(s.FromStageClock ? " clock" : "")}",
                StageFinished s => $"finished {s.StageTimeMs}",
                StageRetired s => $"retired {s.ResultStatus}",
                _ => e.GetType().Name,
            }));
        }
        return lines;
    }

    [Fact]
    public void Pauses_restart_penalties_and_retirement_come_out_as_the_game_reported_them()
    {
        Assert.Equal(new[]
        {
            "started 317",
            // A 23 s pause before this split sends no packets and leaves the stage clock alone.
            "split 1 66362",
            "split 2 70714",
            "split 3 72668",
            // A restart from the pause menu ends the run with status 3, then a new session starts.
            "retired 3",
            "started 317",
            // A 90 s penalty at 0:53 was added to the stage clock and to the split time at once.
            "split 1 164250",
            // An 11 s penalty, a 14 s pause and a 34 s pause come before the retirement.
            "retired 4",
        }, Derive());
    }
}
