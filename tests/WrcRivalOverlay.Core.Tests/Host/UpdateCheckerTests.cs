using System.Net;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.Core.Tests.Host;

public sealed class UpdateCheckerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wrc-update-check-" + Guid.NewGuid().ToString("N"));
    private readonly FakeHttp _http = new();
    private readonly List<PluginRelease> _notified = new();
    private readonly List<string> _log = new();

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    private string NotifiedFile => new PluginPaths(_folder).UpdateNotifiedFile;

    private UpdateChecker Checker(string? installed = "v1.0.1") =>
        new(installed, new HttpClient(_http), NotifiedFile, _notified.Add, _log.Add);

    private static string Latest(string tag) =>
        "{\"tag_name\":\"" + tag + "\",\"name\":\"" + tag + "\",\"draft\":false,\"prerelease\":false," +
        "\"html_url\":\"https://example.com/somewhere-else\"}";

    [Theory]
    [InlineData("v1.0.2", 1, 0, 2)]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData(" v10.0.0 ", 10, 0, 0)]
    public void A_release_tag_reads_as_a_version(string tag, int major, int minor, int patch)
    {
        Assert.Equal(new Version(major, minor, patch), PluginRelease.ParseVersion(tag));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v1.0")]
    [InlineData("v1.0.2-beta")]
    [InlineData("v1.0.2/../../evil")]
    [InlineData("latest")]
    public void Anything_else_is_not_a_release_version(string? tag)
    {
        Assert.Null(PluginRelease.ParseVersion(tag));
    }

    [Fact]
    public void The_notice_names_the_release_and_says_what_a_click_does()
    {
        var release = PluginRelease.FromTag("v1.3.0")!;

        Assert.Equal("WRC rival tower v1.3.0 is out", UpdateChecker.NoticeTitle(release));
        Assert.Equal("Click here for the download page. Your settings and RaceNet sign-in are kept when you update.",
            UpdateChecker.NoticeText);
    }

    [Fact]
    public async Task A_newer_release_is_offered_and_notified()
    {
        _http.Json(Latest("v1.0.2"));
        var checker = Checker();
        PluginRelease? found = null;
        checker.Found += r => found = r;

        await checker.CheckAsync();

        Assert.NotNull(checker.Available);
        Assert.Equal("v1.0.2", checker.Available!.Tag);
        Assert.Equal(new Version(1, 0, 2), checker.Available.Version);
        Assert.Same(checker.Available, found);
        Assert.Equal(new[] { checker.Available }, _notified);
    }

    [Fact]
    public async Task It_asks_GitHub_for_the_latest_release_with_a_user_agent()
    {
        _http.Json(Latest("v1.0.1"));

        await Checker().CheckAsync();

        var request = Assert.Single(_http.Sent).Request;
        Assert.Equal(UpdateChecker.LatestReleaseApi, request.RequestUri);
        Assert.NotEmpty(request.Headers.UserAgent);
    }

    [Fact]
    public async Task The_release_page_is_built_from_the_tag_not_taken_from_the_answer()
    {
        _http.Json(Latest("v1.0.2"));
        var checker = Checker();

        await checker.CheckAsync();

        Assert.Equal(new Uri("https://github.com/soend/wrc-rival-overlay/releases/tag/v1.0.2"), checker.Available!.Page);
    }

    [Theory]
    [InlineData("v1.0.1")]
    [InlineData("v1.0.0")]
    [InlineData("v0.9.9")]
    public async Task The_same_or_an_older_release_is_not_offered(string latest)
    {
        _http.Json(Latest(latest));
        var checker = Checker();

        await checker.CheckAsync();

        Assert.Null(checker.Available);
        Assert.Empty(_notified);
    }

    [Fact]
    public async Task A_version_is_notified_once_even_across_restarts()
    {
        _http.Json(Latest("v1.0.2"));
        await Checker().CheckAsync();
        _http.Json(Latest("v1.0.2"));
        var restarted = Checker();

        await restarted.CheckAsync();

        Assert.Single(_notified);
        // The settings screen still shows it.
        Assert.Equal("v1.0.2", restarted.Available?.Tag);
    }

    [Fact]
    public async Task A_later_release_is_notified_again()
    {
        _http.Json(Latest("v1.0.2"));
        await Checker().CheckAsync();
        _http.Json(Latest("v1.1.0"));

        await Checker().CheckAsync();

        Assert.Equal(new[] { "v1.0.2", "v1.1.0" }, _notified.Select(r => r.Tag));
    }

    [Fact]
    public async Task A_build_from_source_never_asks()
    {
        var checker = Checker(installed: null);

        await checker.CheckAsync();

        Assert.Empty(_http.Sent);
        Assert.Null(checker.Available);
    }

    [Fact]
    public async Task A_failed_request_is_logged_and_keeps_what_was_found_before()
    {
        _http.Json(Latest("v1.0.2"));
        var checker = Checker();
        await checker.CheckAsync();
        _http.Throw(new HttpRequestException("no network"));

        await checker.CheckAsync();

        Assert.Equal("v1.0.2", checker.Available?.Tag);
        Assert.Contains(_log, line => line.StartsWith("Update check: failed", StringComparison.Ordinal) && line.Contains("no network"));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "")]
    [InlineData(HttpStatusCode.OK, "not json")]
    [InlineData(HttpStatusCode.OK, "{\"tag_name\":\"v2.0\"}")]
    [InlineData(HttpStatusCode.OK, "{}")]
    public async Task An_answer_it_cannot_use_offers_nothing(HttpStatusCode status, string body)
    {
        _http.Json(body, status);
        var checker = Checker();

        await checker.CheckAsync();

        Assert.Null(checker.Available);
        Assert.Empty(_notified);
        Assert.Contains(_log, line => line.StartsWith("Update check: ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_notified_file_that_cannot_be_written_still_notifies()
    {
        Directory.CreateDirectory(NotifiedFile);
        _http.Json(Latest("v1.0.2"));

        await Checker().CheckAsync();

        Assert.Single(_notified);
    }
}
