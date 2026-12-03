using System.Net;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.Tower;
using WrcRivalOverlay.Replay;

ReplayOptions options;
try
{
    options = ReplayCommand.Parse(args);
}
catch (ArgumentException e)
{
    Console.Error.WriteLine(e.Message);
    Console.Error.WriteLine();
    Console.Error.WriteLine(ReplayCommand.Usage);
    return 2;
}

ReplaySession replay;
try
{
    replay = ReplaySession.Start(options);
}
catch (Exception e) when (e is IOException || e is InvalidDataException || e is ArgumentOutOfRangeException || e is HttpListenerException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

using (replay)
{
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        stop.Cancel();
    };

    var lastShown = "";
    replay.Tower.StateChanged += state =>
    {
        var shown = state.Phase switch
        {
            OverlayPhase.Hidden => "Tower hidden",
            OverlayPhase.BeforeFirstSplit => $"{state.Stage!.Label}: split 1 not reached",
            OverlayPhase.Finished => $"{state.Stage!.Label}: finish",
            _ => $"{state.Stage!.Label}: split {state.Stage.SplitsDone} of {state.Stage.SplitsTotal}",
        };
        if (shown != lastShown)
            Console.WriteLine(shown);
        lastShown = shown;
    };
    replay.Tower.StatusChanged += status => Console.WriteLine("Status: " + Describe(status));

    Console.WriteLine(replay.Rally is { } rally
        ? $"Rally {rally.RallyId} in club {rally.ClubId}, {rally.Leaderboards.Count} stages."
        : "Time Trial fixtures, no club rally.");
    Console.WriteLine($"Serving http://127.0.0.1:{replay.Port}/ at {options.Speed}x" +
        (options.FromStage is int stage ? $" from stage {stage}." : " from the start of the recording."));
    Console.WriteLine("Ctrl+C stops.");

    try
    {
        await replay.PlayAsync(stop.Token);
        Console.WriteLine("The recording has ended. Still serving until Ctrl+C.");
        await Task.Delay(Timeout.Infinite, stop.Token);
    }
    catch (OperationCanceledException)
    {
    }
}
return 0;

static string Describe(TowerStatus status) => status.Kind switch
{
    TowerStatusKind.Matched when status.Rivals.Count > 0 => $"{Where(status)}, rivals {string.Join(", ", status.Rivals)}",
    TowerStatusKind.Matched => Where(status),
    TowerStatusKind.NoFriendTimes => $"{Where(status)}, no friend has a time",
    TowerStatusKind.RaceNetError => "RaceNet error: " + status.Error,
    _ => status.Kind.ToString(),
};

static string Where(TowerStatus status) =>
    status.Match == null ? status.TimeTrial == null ? "" : $"Time Trial on {status.TimeTrial.RouteName ?? "route " + status.TimeTrial.RouteId}" : $"{status.Match.Label} in {status.Match.ClubName}";
