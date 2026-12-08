using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Telemetry;
using WrcRivalOverlay.Core.Tower;
using WrcRivalOverlay.Web;

namespace WrcRivalOverlay.Replay;

/// <param name="Recording">A trimmed recording, <c>.csv</c> or <c>.csv.gz</c>, or a telemetry save from the app.</param>
/// <param name="Fixtures">A folder with <c>manifest.json</c> and the saved RaceNet responses.</param>
public sealed record ReplayOptions(string Recording, string Fixtures)
{
    /// <summary>The port to serve on, 0 for any free one.</summary>
    public int Port { get; init; } = 8889;

    /// <summary>How many times faster than recorded the samples play.</summary>
    public double Speed { get; init; } = 1;

    /// <summary>The stage to start at, counting from 1, or null to play the whole recording from its first sample.</summary>
    public int? FromStage { get; init; }

    /// <summary>The Driver's display name, or null to take it from the fixtures' boards.</summary>
    public string? Account { get; init; }
}

/// <summary>
/// One replay: the recording's samples go into the same <see cref="LiveOverlay"/> the plugin runs, asking RaceNet
/// through the fixtures and serving the page on <c>127.0.0.1</c>.
/// </summary>
public sealed class ReplaySession : IDisposable
{
    private readonly ReplayOptions _options;
    private readonly IEnumerable<RecordedSample> _samples;
    private readonly ScaledClock _clock;
    private readonly LiveOverlay _overlay;

    private ReplaySession(ReplayOptions options, IEnumerable<RecordedSample> samples, ScaledClock clock, FixtureRally? rally, LiveOverlay overlay)
    {
        _options = options;
        _samples = samples;
        _clock = clock;
        Rally = rally;
        _overlay = overlay;
    }

    public int Port => _overlay.Port!.Value;

    /// <summary>The club rally the fixtures hold. Null for a Time Trial fixtures folder.</summary>
    public FixtureRally? Rally { get; }

    public RivalTower Tower => _overlay.Tower;

    /// <summary>Opens the fixtures and starts serving. Nothing plays until <see cref="PlayAsync"/>.</summary>
    /// <exception cref="IOException">The recording or the port could not be opened.</exception>
    /// <exception cref="InvalidDataException">The recording is a telemetry save of another version.</exception>
    public static ReplaySession Start(ReplayOptions options)
    {
        var samples = ReplayRecording.Read(options.Recording);
        var transport = new FixtureTransport(options.Fixtures);
        var rally = LiveFixtures.IsTimeTrialOnly(transport) ? null : LiveFixtures.Apply(transport, options.FromStage ?? 1);
        var clock = new ScaledClock(options.Speed, DateTimeOffset.UtcNow);
        var account = options.Account ?? rally?.DriverName ?? "Driver";
        // SimHub sends nothing between stages, and the result hold only ends on a refresh. Once a second of replay time,
        // as in the plugin.
        var every = clock.ToReal(TimeSpan.FromSeconds(1));
        if (every < TimeSpan.FromMilliseconds(10))
            every = TimeSpan.FromMilliseconds(10);
        var overlay = new LiveOverlay(transport, new FixedToken(), clock, () => new TowerSettings(), () => account,
            port => new HttpListenerOverlayListener(port), every);
        overlay.Start(options.Port);
        if (overlay.ServerError != null)
        {
            overlay.Dispose();
            throw new IOException(overlay.ServerError);
        }
        return new ReplaySession(options, samples, clock, rally, overlay);
    }

    /// <summary>Pushes every sample at its recorded time, scaled by the speed. Ends after the last one.</summary>
    public async Task PlayAsync(CancellationToken cancellationToken)
    {
        var samples = _samples;
        if (_options.FromStage is int stage)
            samples = RecordingStages.From(samples, stage);

        DateTimeOffset? start = null;
        var first = 0.0;
        foreach (var recorded in samples)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (start == null)
            {
                start = _clock.UtcNow;
                first = recorded.RecordingSeconds;
            }
            var wait = start.Value + TimeSpan.FromSeconds(recorded.RecordingSeconds - first) - _clock.UtcNow;
            if (wait > TimeSpan.Zero)
                await _clock.Delay(wait, cancellationToken).ConfigureAwait(false);
            _overlay.Push(recorded.Sample);
        }
    }

    public void Dispose() => _overlay.Dispose();

    /// <summary>The fixtures don't check tokens, so any will do.</summary>
    private sealed class FixedToken : IAccessTokenProvider
    {
        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("replay");

        public Task<string?> RenewAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("replay");
    }
}
