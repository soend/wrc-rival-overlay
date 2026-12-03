using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.RaceNet;

namespace WrcRivalOverlay.Replay;

/// <summary>
/// Answers RaceNet requests from a fixtures folder: <c>manifest.json</c> maps each request path to the file holding
/// its body. <see cref="Overrides"/> replace a body, and a path in neither gets a 404.
/// </summary>
public sealed class FixtureTransport : IRaceNetTransport
{
    public FixtureTransport(string folder)
    {
        Folder = folder;
        Manifest = JObject.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json"))).Properties()
            .ToDictionary(p => p.Name, p => (string)p.Value!);
    }

    public string Folder { get; }

    /// <summary>Request path to file name, as saved.</summary>
    public IReadOnlyDictionary<string, string> Manifest { get; }

    /// <summary>Bodies that answer a path in place of its saved file.</summary>
    public Dictionary<string, string> Overrides { get; } = new();

    public string Read(string fileName) => File.ReadAllText(Path.Combine(Folder, fileName));

    public Task<RaceNetResponse> GetAsync(string path, string accessToken, CancellationToken cancellationToken)
    {
        if (Overrides.TryGetValue(path, out var body))
            return Task.FromResult(new RaceNetResponse(200, body));
        if (Manifest.TryGetValue(path, out var file))
            return Task.FromResult(new RaceNetResponse(200, Read(file)));
        return Task.FromResult(new RaceNetResponse(404, "{}"));
    }
}
