using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Replay;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>A clock that only moves when the code under test waits on it, so waits finish at once.</summary>
internal sealed class FakeClock : IClock
{
    public DateTimeOffset UtcNow { get; private set; } = new DateTimeOffset(2026, 10, 16, 12, 23, 0, TimeSpan.Zero);

    public List<TimeSpan> Delays { get; } = new();

    private readonly List<TaskCompletionSource> _held = new();

    /// <summary>When true, a wait stays pending until it is cancelled or <see cref="ReleaseWaits"/> ends it, as a long real wait would.</summary>
    public bool HoldWaits { get; set; }

    /// <summary>When set, only waits of this length are held, as <see cref="HoldWaits"/> holds them all.</summary>
    public TimeSpan? HoldWaitsOf { get; set; }

    /// <summary>Ends every wait held so far, as if its time had passed.</summary>
    public void ReleaseWaits()
    {
        var held = _held.ToList();
        _held.Clear();
        foreach (var wait in held)
            wait.TrySetResult();
    }

    public void Advance(TimeSpan by) => UtcNow += by;

    public Task Delay(TimeSpan duration, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if ((HoldWaits || duration == HoldWaitsOf) && duration > TimeSpan.Zero)
        {
            var wait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            cancellationToken.Register(() => wait.TrySetCanceled(cancellationToken));
            _held.Add(wait);
            return wait.Task;
        }
        if (duration > TimeSpan.Zero)
        {
            Delays.Add(duration);
            UtcNow += duration;
        }
        return Task.CompletedTask;
    }
}

internal sealed class FakeTokens : IAccessTokenProvider
{
    public string? Current { get; set; } = "token-1";

    /// <summary>The tokens handed out by successive renewals. Null in the queue means renewal fails.</summary>
    public Queue<string?> Renewals { get; } = new();

    public int RenewCount { get; private set; }

    public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult(Current);

    public Task<string?> RenewAccessTokenAsync(CancellationToken cancellationToken)
    {
        RenewCount++;
        Current = Renewals.Count > 0 ? Renewals.Dequeue() : null;
        return Task.FromResult(Current);
    }
}

internal sealed record SentRequest(string Path, string Token, DateTimeOffset At);

/// <summary>
/// Answers through the replay host's <see cref="FixtureTransport"/> on the Rally Scandia fixtures, with scripted
/// answers on top. Every request is recorded with the fake clock's time.
/// </summary>
internal sealed class FakeTransport : IRaceNetTransport
{
    private readonly FakeClock _clock;
    private readonly Dictionary<string, Queue<Func<RaceNetResponse>>> _scripted = new();

    /// <param name="folder">The fixtures folder to answer from. Rally Scandia's when left out.</param>
    public FakeTransport(FakeClock clock, string? folder = null)
    {
        _clock = clock;
        Fixtures = new FixtureTransport(folder ?? Tests.Fixtures.RaceNetFolder);
    }

    public FixtureTransport Fixtures { get; }

    public List<SentRequest> Sent { get; } = new();

    /// <summary>Bodies that replace the fixture for a path on every request.</summary>
    public Dictionary<string, string> Bodies => Fixtures.Overrides;

    /// <summary>Runs inside every request, before it is answered.</summary>
    public Func<string, Task>? OnRequest { get; set; }

    /// <summary>Answers used once each, in order, for a path before falling back to the fixture.</summary>
    public void Script(string path, params Func<RaceNetResponse>[] answers)
    {
        if (!_scripted.TryGetValue(path, out var queue))
            _scripted[path] = queue = new Queue<Func<RaceNetResponse>>();
        foreach (var answer in answers)
            queue.Enqueue(answer);
    }

    public int CountTo(string path) => Sent.Count(r => r.Path == path);

    public async Task<RaceNetResponse> GetAsync(string path, string accessToken, CancellationToken cancellationToken)
    {
        Sent.Add(new SentRequest(path, accessToken, _clock.UtcNow));
        if (OnRequest != null)
            await OnRequest(path);
        if (_scripted.TryGetValue(path, out var queue) && queue.Count > 0)
            return queue.Dequeue()();
        return await Fixtures.GetAsync(path, accessToken, cancellationToken);
    }
}

internal static class Paths
{
    public const string Memberships = "wrc2023clubs/memberships/active?take=20&skip=0&includeChampionship=true";
    public const string Club = "wrc2023clubs/10002?includeChampionship=true";

    public static string ClubOf(string clubId) => $"wrc2023clubs/{clubId}?includeChampionship=true";

    public static string Board(string leaderboardId, bool cumulative, string clubId = "10002") =>
        $"wrc2023clubs/{clubId}/leaderboard/{leaderboardId}?SortCumulative={(cumulative ? "true" : "false")}&MaxResultCount=20&FocusOnMe=false&Platform=0";

    public const string RouteNames = "wrc2023Stats/values";

    public static string FriendsBoard(int routeId, int vehicleClassId, bool wet = false) =>
        $"wrc2023Stats/leaderboard/{routeId}/{vehicleClassId}/{(wet ? 1 : 0)}/friends?platform=0&MaxResultCount=20";

    public static string EveryoneBoard(int routeId, int vehicleClassId, bool wet = false) =>
        $"wrc2023Stats/leaderboard/{routeId}/{vehicleClassId}/{(wet ? 1 : 0)}?maxResultCount=20&focusOnMe=true&platform=0";

    public static string Splits(string leaderboardId, string wrcPlayerId) =>
        $"wrc2023Stats/performanceAnalysis/ghost?LeaderboardId={leaderboardId}&WrcPlayerId={wrcPlayerId}";
}
