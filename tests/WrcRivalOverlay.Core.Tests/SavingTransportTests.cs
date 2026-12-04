using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.RaceNet;

namespace WrcRivalOverlay.Core.Tests;

public sealed class SavingTransportTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "saving-transport-" + Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new();
    private readonly Answers _inner = new();
    private readonly List<string> _log = new();
    private bool _on = true;

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private SavingTransport Saving() => new(_inner, _root, () => _on, _clock, _log.Add);

    private string Session() => Assert.Single(Directory.GetDirectories(_root));

    private static List<JObject> Requests(string session) =>
        File.ReadAllLines(Path.Combine(session, "requests.jsonl"))
            .Select(l => JObject.Load(new JsonTextReader(new StringReader(l)) { DateParseHandling = DateParseHandling.None }))
            .ToList();

    [Fact]
    public async Task Each_answer_is_saved_to_its_own_file_and_listed_in_order()
    {
        var saving = Saving();
        _inner.Answer("wrc2023clubs/10002?includeChampionship=true", 200, "{\"club\":1}");
        _inner.Answer("wrc2023Stats/values", 200, "{\"routes\":{}}");

        var first = await saving.GetAsync("wrc2023clubs/10002?includeChampionship=true", "secret-token", default);
        _clock.Advance(TimeSpan.FromSeconds(5));
        await saving.GetAsync("wrc2023Stats/values", "secret-token", default);

        Assert.Equal("{\"club\":1}", first.Body);
        var session = Session();
        var requests = Requests(session);
        Assert.Equal(new[] { "wrc2023clubs/10002?includeChampionship=true", "wrc2023Stats/values" }, requests.Select(r => (string?)r["path"]));
        Assert.Equal(new[] { "0001.json", "0002.json" }, requests.Select(r => (string?)r["file"]));
        Assert.Equal(new[] { 200, 200 }, requests.Select(r => (int)r["status"]!));
        Assert.Equal("2026-10-16T12:23:05.0000000+00:00", (string?)requests[1]["at"]);
        Assert.Equal("{\"club\":1}", File.ReadAllText(Path.Combine(session, "0001.json")));
        Assert.Equal("{\"routes\":{}}", File.ReadAllText(Path.Combine(session, "0002.json")));
    }

    [Fact]
    public async Task The_same_path_asked_twice_is_saved_twice()
    {
        var saving = Saving();
        _inner.Answer("board", 200, "{\"v\":1}");
        await saving.GetAsync("board", "t", default);
        _inner.Answer("board", 200, "{\"v\":2}");
        await saving.GetAsync("board", "t", default);

        var session = Session();
        Assert.Equal(2, Requests(session).Count);
        Assert.Equal("{\"v\":2}", File.ReadAllText(Path.Combine(session, "0002.json")));
    }

    [Fact]
    public async Task An_empty_board_is_listed_without_a_file()
    {
        var saving = Saving();
        _inner.Answer("empty", 204, null);

        await saving.GetAsync("empty", "t", default);

        var request = Assert.Single(Requests(Session()));
        Assert.Equal(204, (int)request["status"]!);
        Assert.Equal(JTokenType.Null, request["file"]!.Type);
    }

    [Fact]
    public async Task Failed_requests_and_the_token_are_never_written()
    {
        var saving = Saving();
        _inner.Answer("denied", 401, "{\"error\":\"no\"}");
        _inner.Answer("ok", 200, "{}");

        await saving.GetAsync("denied", "secret-token", default);
        await saving.GetAsync("ok", "secret-token", default);

        var session = Session();
        Assert.Equal(new[] { "ok" }, Requests(session).Select(r => (string?)r["path"]));
        Assert.DoesNotContain(Directory.GetFiles(session), f => File.ReadAllText(f).Contains("secret-token"));
    }

    [Fact]
    public async Task Nothing_is_written_while_the_setting_is_off()
    {
        _on = false;
        var saving = Saving();
        _inner.Answer("ok", 200, "{}");

        var answer = await saving.GetAsync("ok", "t", default);

        Assert.Equal(200, answer.StatusCode);
        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public async Task Turning_it_on_later_starts_saving_from_then()
    {
        _on = false;
        var saving = Saving();
        _inner.Answer("a", 200, "{}");
        _inner.Answer("b", 200, "{}");
        await saving.GetAsync("a", "t", default);

        _on = true;
        await saving.GetAsync("b", "t", default);

        Assert.Equal(new[] { "b" }, Requests(Session()).Select(r => (string?)r["path"]));
    }

    [Fact]
    public async Task A_failed_write_is_logged_once_and_the_answer_still_comes_back()
    {
        // A file where the folder should be makes every write fail.
        File.WriteAllText(_root, "in the way");
        try
        {
            var saving = Saving();
            _inner.Answer("ok", 200, "{\"fine\":true}");

            var first = await saving.GetAsync("ok", "t", default);
            var second = await saving.GetAsync("ok", "t", default);

            Assert.Equal("{\"fine\":true}", first.Body);
            Assert.Equal("{\"fine\":true}", second.Body);
            Assert.StartsWith("Saving RaceNet data failed: ", Assert.Single(_log));
        }
        finally
        {
            File.Delete(_root);
        }
    }

    private sealed class Answers : IRaceNetTransport
    {
        private readonly Dictionary<string, RaceNetResponse> _answers = new();

        public void Answer(string path, int status, string? body) => _answers[path] = new RaceNetResponse(status, body);

        public Task<RaceNetResponse> GetAsync(string path, string accessToken, CancellationToken cancellationToken) =>
            Task.FromResult(_answers[path]);
    }
}
