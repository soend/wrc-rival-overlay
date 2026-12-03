using WrcRivalOverlay.Core.Telemetry;

namespace WrcRivalOverlay.Replay;

public static class RecordingStages
{
    /// <summary>
    /// The samples from the first one of stage <paramref name="stage"/>, counting from 1. A stage starts where a
    /// sample outside a shakedown is on a different route from the last such sample, so a restart on the same route
    /// stays in its stage. Shakedowns are not counted.
    /// </summary>
    public static IEnumerable<RecordedSample> From(IEnumerable<RecordedSample> samples, int stage)
    {
        var seen = 0;
        int? route = null;
        var started = false;
        foreach (var recorded in samples)
        {
            var sample = recorded.Sample;
            if (!started && !sample.Shakedown && sample.RouteId != 0 && sample.RouteId != route)
            {
                route = sample.RouteId;
                started = ++seen == stage;
            }
            if (started)
                yield return recorded;
        }
    }
}
