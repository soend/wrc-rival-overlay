using System.Collections.Concurrent;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Web;

namespace WrcRivalOverlay.Core.Tests.App;

public sealed class TestTowerPreviewTests : IDisposable
{
    private readonly StepClock _clock = new();
    private readonly HttpClient _http = new();
    private readonly PluginSettings _settings = new();
    private TestTowerPreview? _preview;

    public void Dispose()
    {
        _preview?.Dispose();
        _http.Dispose();
    }

    private TestTowerPreview Preview(Func<int, IOverlayListener>? listen = null)
    {
        _preview = new TestTowerPreview(_clock, () => _settings.Clone(), listen ?? (port => new HttpListenerOverlayListener(port)), _ => { });
        return _preview;
    }

    [Fact]
    public async Task It_serves_the_test_tower_on_a_port_of_its_own_at_once()
    {
        var asked = new List<int>();
        var preview = Preview(port =>
        {
            asked.Add(port);
            return new HttpListenerOverlayListener(port);
        });

        preview.Start();

        Assert.Equal(new[] { 0 }, asked);
        Assert.StartsWith("http://127.0.0.1:", preview.Address, StringComparison.Ordinal);
        Assert.DoesNotContain(":" + PluginSettings.DefaultPort + "/", preview.Address, StringComparison.Ordinal);
        var state = JObject.Parse(await _http.GetStringAsync(preview.Address + "state"));
        Assert.Equal("test", (string?)state["source"]);
        Assert.NotEqual("hidden", (string?)state["phase"]);
    }

    [Fact]
    public async Task It_always_shows_the_tower_and_skips_the_test_towers_hidden_pauses()
    {
        var preview = Preview();
        preview.Start();
        var phases = new List<OverlayPhase>();

        for (var step = 0; step < 16; step++)
        {
            await _clock.ReleaseNext();
            phases.Add(preview.State!.Phase);
        }

        Assert.DoesNotContain(OverlayPhase.Hidden, phases);
        Assert.Contains(OverlayPhase.Finished, phases);
        Assert.Contains(OverlayPhase.BeforeFirstSplit, phases);
    }

    [Fact]
    public void It_shows_the_tower_even_with_Tower_on_switched_off()
    {
        _settings.TowerOn = false;

        var preview = Preview();
        preview.Start();

        Assert.NotEqual(OverlayPhase.Hidden, preview.State!.Phase);
    }

    [Fact]
    public void An_appearance_change_shows_at_once_on_the_step_showing()
    {
        var preview = Preview();
        preview.Start();
        var phase = preview.State!.Phase;

        _settings.SizePercent = 150;
        _settings.AheadColor = "#00ff00";
        preview.Refresh();

        Assert.Equal(phase, preview.State!.Phase);
        Assert.Equal(1.5, preview.State.Appearance!.Scale);
        Assert.Equal("#00ff00", preview.State.Appearance.AheadColor);
    }

    [Fact]
    public void Rivals_per_side_shows_at_once_on_a_split_with_every_rival()
    {
        var preview = Preview();
        preview.Start();
        Assert.Equal(OverlayPhase.BeforeFirstSplit, preview.State!.Phase);

        _settings.RivalsPerSide = 3;
        preview.Refresh();

        // Before the first split one rival has not joined, so the preview goes to the split that has them all.
        Assert.Equal(OverlayPhase.Running, preview.State!.Phase);
        Assert.Equal(2, preview.State.Stage!.SplitsDone);
        Assert.Equal(7, preview.State.Rows!.Count);

        _settings.RivalsPerSide = 1;
        preview.Refresh();

        Assert.Equal(2, preview.State!.Stage!.SplitsDone);
        Assert.Equal(3, preview.State.Rows!.Count);
    }

    [Fact]
    public void Tower_order_shows_at_once_on_a_split_where_the_orders_differ()
    {
        var preview = Preview();
        preview.Start();

        _settings.TowerOrder = Gaps.TowerOrder.StageTime;
        preview.Refresh();

        var state = preview.State!;
        Assert.Equal(2, state.Stage!.SplitsDone);
        Assert.Equal(OverlayOrder.Stage, state.Order);
        Assert.NotEqual(state.Rows!.Select(r => r.Position).OrderBy(p => p), state.Rows!.Select(r => r.Position));
    }

    [Fact]
    public async Task A_change_on_a_split_stays_on_that_split()
    {
        var preview = Preview();
        preview.Start();
        await _clock.ReleaseNext();
        Assert.Equal(1, preview.State!.Stage!.SplitsDone);

        _settings.RivalsPerSide = 3;
        _settings.TowerOrder = Gaps.TowerOrder.StageTime;
        preview.Refresh();

        Assert.Equal(1, preview.State!.Stage!.SplitsDone);
        Assert.Equal(OverlayOrder.Stage, preview.State.Order);
        // Tamm joins at the second split, so six of the seven rows are up.
        Assert.Equal(6, preview.State.Rows!.Count);
    }

    [Fact]
    public async Task Standings_rows_shows_the_standings_at_once_and_the_preview_goes_on_from_there()
    {
        _settings.StandingsOn = true;
        var preview = Preview();
        preview.Start();

        _settings.StandingsRows = 5;
        preview.Refresh();

        Assert.Equal(OverlayPhase.Standings, preview.State!.Phase);
        Assert.Equal(6, preview.State.Standings!.Rows.Count);

        await _clock.ReleaseNext();
        Assert.Equal(OverlayPhase.BeforeFirstSplit, preview.State!.Phase);
        await _clock.ReleaseNext();
        Assert.Equal(1, preview.State!.Stage!.SplitsDone);
    }

    [Fact]
    public void Switching_Rally_standings_on_shows_the_standings_and_off_goes_back_to_the_tower()
    {
        var preview = Preview();
        preview.Start();

        _settings.StandingsOn = true;
        preview.Refresh();
        Assert.Equal(OverlayPhase.Standings, preview.State!.Phase);

        _settings.StandingsOn = false;
        preview.Refresh();
        Assert.Equal(OverlayPhase.BeforeFirstSplit, preview.State!.Phase);
    }

    [Fact]
    public void Standings_rows_changes_nothing_on_screen_while_the_standings_are_off()
    {
        var preview = Preview();
        preview.Start();

        _settings.StandingsRows = 5;
        preview.Refresh();

        Assert.Equal(OverlayPhase.BeforeFirstSplit, preview.State!.Phase);
    }

    [Fact]
    public void After_dispose_the_port_is_closed_and_nothing_runs()
    {
        var listeners = new List<HttpListenerOverlayListener>();
        var preview = Preview(port =>
        {
            var listener = new HttpListenerOverlayListener(port);
            listeners.Add(listener);
            return listener;
        });
        preview.Start();
        var address = preview.Address!;

        preview.Dispose();

        Assert.True(_clock.AllCancelled);
        Assert.ThrowsAny<Exception>(() => _http.GetStringAsync(address + "state").GetAwaiter().GetResult());
    }

    /// <summary>A clock whose waits end one at a time when the test says so.</summary>
    private sealed class StepClock : IClock
    {
        private readonly ConcurrentQueue<TaskCompletionSource> _waits = new();
        private readonly List<CancellationToken> _tokens = new();

        public DateTimeOffset UtcNow => new(2026, 12, 8, 18, 0, 0, TimeSpan.Zero);

        public bool AllCancelled
        {
            get
            {
                lock (_tokens)
                    return _tokens.All(t => t.IsCancellationRequested);
            }
        }

        public Task Delay(TimeSpan duration, CancellationToken cancellationToken)
        {
            var wait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            cancellationToken.Register(() => wait.TrySetCanceled(cancellationToken));
            lock (_tokens)
                _tokens.Add(cancellationToken);
            _waits.Enqueue(wait);
            return wait.Task;
        }

        /// <summary>
        /// Ends the wait under way and returns once the next one has begun. A wait the preview itself ended, to go
        /// to another step, is passed over.
        /// </summary>
        public async Task ReleaseNext()
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            TaskCompletionSource? wait;
            while (!_waits.TryDequeue(out wait) || !wait.TrySetResult())
            {
                if (DateTime.UtcNow > until)
                    throw new TimeoutException("Nothing waited.");
                await Task.Delay(5);
            }
            while (_waits.IsEmpty)
            {
                if (DateTime.UtcNow > until)
                    throw new TimeoutException("Nothing waited after the release.");
                await Task.Delay(5);
            }
        }
    }
}
