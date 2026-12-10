using Newtonsoft.Json.Linq;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Web;

namespace WrcRivalOverlay.Core.Tests.App;

public sealed class TestTowerPreviewTests : IDisposable
{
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
        _preview = new TestTowerPreview(() => _settings.Clone(), listen ?? (port => new HttpListenerOverlayListener(port)), _ => { });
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
    public void It_opens_on_the_second_split_and_stays_there()
    {
        var preview = Preview();
        preview.Start();

        Assert.Equal(TestTowerPreview.FullTowerStep, preview.Step);
        Assert.Equal(OverlayPhase.Running, preview.State!.Phase);
        Assert.Equal(2, preview.State.Stage!.SplitsDone);
        Assert.Equal(5, preview.State.Rows!.Count);
    }

    [Theory]
    [InlineData(0, OverlayPhase.BeforeFirstSplit, 0)]
    [InlineData(1, OverlayPhase.Running, 1)]
    [InlineData(3, OverlayPhase.Running, 3)]
    [InlineData(4, OverlayPhase.Finished, 4)]
    public void The_Driver_chooses_which_moment_of_the_stage_shows(int step, OverlayPhase phase, int splitsDone)
    {
        var preview = Preview();
        preview.Start();

        preview.Show(step);

        Assert.Equal(step, preview.Step);
        Assert.Equal(phase, preview.State!.Phase);
        Assert.Equal(splitsDone, preview.State.Stage!.SplitsDone);
    }

    [Fact]
    public void The_rally_standings_show_even_with_Rally_standings_off()
    {
        _settings.StandingsOn = false;
        _settings.StandingsRows = 7;
        var preview = Preview();
        preview.Start();

        preview.Show(TestTowerPreview.StandingsStep);

        Assert.Equal(OverlayPhase.Standings, preview.State!.Phase);
        Assert.Equal(8, preview.State.Standings!.Rows.Count);
    }

    [Theory]
    [InlineData(-3, 0)]
    [InlineData(99, TestTowerPreview.StandingsStep)]
    public void A_step_out_of_range_is_held_to_the_nearest(int asked, int shown)
    {
        var preview = Preview();
        preview.Start();

        preview.Show(asked);

        Assert.Equal(shown, preview.Step);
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
        preview.Show(4);

        _settings.SizePercent = 150;
        _settings.AheadColor = "#00ff00";
        preview.Refresh();

        Assert.Equal(4, preview.Step);
        Assert.Equal(1.5, preview.State!.Appearance!.Scale);
        Assert.Equal("#00ff00", preview.State.Appearance.AheadColor);
    }

    [Fact]
    public void Rivals_per_side_and_tower_order_show_at_once_on_the_step_showing()
    {
        var preview = Preview();
        preview.Start();
        preview.Show(1);

        _settings.RivalsPerSide = 3;
        _settings.TowerOrder = Gaps.TowerOrder.StageTime;
        preview.Refresh();

        Assert.Equal(1, preview.Step);
        Assert.Equal(OverlayOrder.Stage, preview.State!.Order);
        // Tamm joins at the second split, so six of the seven rows are up.
        Assert.Equal(6, preview.State.Rows!.Count);

        _settings.RivalsPerSide = 1;
        preview.Refresh();

        Assert.Equal(3, preview.State!.Rows!.Count);
    }

    [Fact]
    public void Tower_order_before_the_first_split_goes_to_a_split_where_the_orders_differ()
    {
        var preview = Preview();
        preview.Start();
        preview.Show(0);

        _settings.TowerOrder = Gaps.TowerOrder.StageTime;
        preview.Refresh();

        var state = preview.State!;
        Assert.Equal(TestTowerPreview.FullTowerStep, preview.Step);
        Assert.Equal(OverlayOrder.Stage, state.Order);
        Assert.NotEqual(state.Rows!.Select(r => r.Position).OrderBy(p => p), state.Rows!.Select(r => r.Position));
    }

    [Fact]
    public void Rivals_per_side_before_the_first_split_stays_there()
    {
        var preview = Preview();
        preview.Start();
        preview.Show(0);

        _settings.RivalsPerSide = 1;
        preview.Refresh();

        Assert.Equal(0, preview.Step);
        Assert.Equal(3, preview.State!.Rows!.Count);
    }

    [Fact]
    public void Standings_rows_shows_the_standings_at_once_whether_Rally_standings_is_on_or_off()
    {
        var preview = Preview();
        preview.Start();

        _settings.StandingsRows = 5;
        preview.Refresh();

        Assert.Equal(TestTowerPreview.StandingsStep, preview.Step);
        Assert.Equal(6, preview.State!.Standings!.Rows.Count);
    }

    [Fact]
    public void Switching_Rally_standings_on_shows_the_standings_and_off_goes_back_to_the_stage()
    {
        var preview = Preview();
        preview.Start();
        preview.Show(4);

        _settings.StandingsOn = true;
        preview.Refresh();
        Assert.Equal(TestTowerPreview.StandingsStep, preview.Step);

        _settings.StandingsOn = false;
        preview.Refresh();
        Assert.Equal(4, preview.Step);
        Assert.Equal(OverlayPhase.Finished, preview.State!.Phase);
    }

    [Fact]
    public void A_rival_setting_changed_while_the_standings_show_goes_back_to_the_stage()
    {
        var preview = Preview();
        preview.Start();
        preview.Show(3);
        preview.Show(TestTowerPreview.StandingsStep);

        _settings.RivalsPerSide = 3;
        preview.Refresh();

        Assert.Equal(3, preview.Step);
        Assert.Equal(7, preview.State!.Rows!.Count);
    }

    [Fact]
    public void A_look_setting_changed_while_the_standings_show_stays_on_the_standings()
    {
        var preview = Preview();
        preview.Start();
        preview.Show(TestTowerPreview.StandingsStep);

        _settings.SizePercent = 80;
        _settings.ResultHoldSeconds = 30;
        preview.Refresh();

        Assert.Equal(TestTowerPreview.StandingsStep, preview.Step);
        Assert.Equal(0.8, preview.State!.Appearance!.Scale);
    }

    [Fact]
    public void After_dispose_the_port_is_closed()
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

        Assert.ThrowsAny<Exception>(() => _http.GetStringAsync(address + "state").GetAwaiter().GetResult());
    }
}
