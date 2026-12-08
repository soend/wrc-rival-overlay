using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.Overlay;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>
/// dev/overlay-harness replays the test tower from a JSON file. This keeps the file in step with the core.
/// Set WRC_UPDATE_HARNESS=1 when running the tests to rewrite it.
/// </summary>
public class HarnessFileTests
{
    private static readonly string HarnessFile = Path.Combine(Fixtures.RepoRoot, "dev", "overlay-harness", "test-tower.json");

    [Fact]
    public void The_harness_file_holds_the_current_test_tower()
    {
        var steps = new JArray(TestTower.Sequence(OverlayAppearance.Default, TimeSpan.FromSeconds(15), standingsRows: 10).Select(s =>
            new JObject
            {
                ["durationMs"] = (long)s.Duration.TotalMilliseconds,
                ["state"] = JObject.Parse(s.State.ToJson()),
            }));
        var expected = steps.ToString(Formatting.Indented) + "\n";

        if (Environment.GetEnvironmentVariable("WRC_UPDATE_HARNESS") == "1")
            File.WriteAllText(HarnessFile, expected);

        Assert.True(File.Exists(HarnessFile) && File.ReadAllText(HarnessFile).Replace("\r\n", "\n") == expected,
            $"{HarnessFile} is out of date. Run the tests with WRC_UPDATE_HARNESS=1 to rewrite it.");
    }
}
