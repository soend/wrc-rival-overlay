using System.Net;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Web;

namespace WrcRivalOverlay.Core.Tests;

public sealed class OverlayServerTests : IDisposable
{
    private const string Page = "<!doctype html><title>tower</title>";

    private readonly OverlayServer _server = OverlayServer.Start(new HttpListenerOverlayListener(0), Page);
    private readonly HttpClient _http = new();

    private static readonly OverlayState[] Steps =
        TestTower.Sequence(OverlayAppearance.Default, TimeSpan.FromSeconds(15)).Select(s => s.State).ToArray();

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private Uri Url(string path) => new($"http://127.0.0.1:{_server.Port}{path}");

    public void Dispose()
    {
        _http.Dispose();
        _server.Dispose();
    }

    [Fact]
    public async Task The_root_answers_with_the_page()
    {
        var response = await _http.GetAsync(Url("/"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Page, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task State_is_hidden_before_anything_is_published()
    {
        var response = await _http.GetAsync(Url("/state"));

        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("""{"version":1,"phase":"hidden","source":"live","splitSeq":0}""", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task State_answers_with_the_last_state_published()
    {
        _server.Publish(Steps[1]);
        var last = Steps[2];
        _server.Publish(last);

        Assert.Equal(last.ToJson(), await _http.GetStringAsync(Url("/state")));
    }

    [Fact]
    public async Task Events_start_with_the_current_state_and_then_carry_every_change_in_order()
    {
        _server.Publish(Steps[1]);
        using var events = await EventStreamReader.OpenAsync(_http, Url("/events"));

        Assert.Equal("text/event-stream", events.ContentType);
        Assert.Equal(Steps[1].ToJson(), await events.NextStateAsync(Wait));

        foreach (var step in Steps.Skip(2))
            _server.Publish(step);
        foreach (var step in Steps.Skip(2))
            Assert.Equal(step.ToJson(), await events.NextStateAsync(Wait));
    }

    [Fact]
    public async Task Events_open_with_the_version_of_the_page_being_served()
    {
        using var events = await EventStreamReader.OpenAsync(_http, Url("/events"));

        var first = await events.NextAsync(Wait);

        Assert.Equal("page", first!.Event);
        Assert.Equal(_server.PageVersion, first.Data);
        Assert.Matches("^[0-9a-f]{16}$", _server.PageVersion);
    }

    [Fact]
    public void A_different_page_has_a_different_version()
    {
        using var other = OverlayServer.Start(new HttpListenerOverlayListener(0), Page + "<!-- changed -->");
        using var same = OverlayServer.Start(new HttpListenerOverlayListener(0), Page);

        Assert.NotEqual(_server.PageVersion, other.PageVersion);
        Assert.Equal(_server.PageVersion, same.PageVersion);
    }

    [Fact]
    public async Task Every_listener_gets_every_change()
    {
        using var first = await EventStreamReader.OpenAsync(_http, Url("/events"));
        using var second = await EventStreamReader.OpenAsync(_http, Url("/events"));
        await first.NextStateAsync(Wait);
        await second.NextStateAsync(Wait);

        _server.Publish(Steps[3]);

        Assert.Equal(Steps[3].ToJson(), await first.NextStateAsync(Wait));
        Assert.Equal(Steps[3].ToJson(), await second.NextStateAsync(Wait));
    }

    [Fact]
    public async Task A_listener_that_leaves_does_not_stop_the_others()
    {
        using var server = OverlayServer.Start(new HttpListenerOverlayListener(0), Page, keepAlive: TimeSpan.FromMilliseconds(20));
        var url = new Uri($"http://127.0.0.1:{server.Port}/events");
        using var staying = await EventStreamReader.OpenAsync(_http, url);
        var leaving = await EventStreamReader.OpenAsync(_http, url);
        await staying.NextStateAsync(Wait);
        await leaving.NextStateAsync(Wait);

        leaving.Dispose();
        await Task.Delay(100);
        foreach (var step in Steps)
            server.Publish(step);

        foreach (var step in Steps)
            Assert.Equal(step.ToJson(), await staying.NextStateAsync(Wait));
    }

    [Fact]
    public async Task A_quiet_stream_gets_a_comment_line_every_interval()
    {
        using var server = OverlayServer.Start(new HttpListenerOverlayListener(0), Page, keepAlive: TimeSpan.FromMilliseconds(100));
        using var events = await EventStreamReader.OpenAsync(_http, new Uri($"http://127.0.0.1:{server.Port}/events"));
        await events.NextStateAsync(Wait);

        var started = DateTime.UtcNow;
        var first = await events.NextAsync(Wait);
        var second = await events.NextAsync(Wait);

        Assert.Equal("", first!.Comment);
        Assert.Equal("", second!.Comment);
        Assert.InRange(DateTime.UtcNow - started, TimeSpan.FromMilliseconds(150), TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task An_unknown_path_is_not_found()
    {
        var response = await _http.GetAsync(Url("/favicon.ico"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
