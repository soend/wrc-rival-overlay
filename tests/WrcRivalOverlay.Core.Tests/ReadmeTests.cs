using System.Text.RegularExpressions;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>
/// The README quotes the plugin's own words: status lines, the notice on stream, list entries. A quote that no
/// longer matches the source sends a Driver looking for text the plugin never shows.
/// </summary>
public class ReadmeTests
{
    /// <summary>Quotes of text the plugin does not own, each with where it comes from.</summary>
    private static readonly Dictionary<string, string> NotFromThePlugin = new()
    {
        ["Game is properly configured"] = "SimHub's game configuration screen",
        ["Waiting for data"] = "SimHub's Home screen",
        ["Source code"] = "GitHub's release page",
        ["P8 or better"] = "an example of a bounded place",
        ["Time Trial, Bergsøytjønn, wet"] = "an example of the Time Trial status line",
    };

    [Fact]
    public void Every_quote_in_the_user_sections_is_text_the_plugin_shows()
    {
        var missing = UserSectionQuotes()
            .Where(quote => !NotFromThePlugin.ContainsKey(quote) && !PluginText.Value.Contains(Normalise(quote)))
            .ToList();

        Assert.True(missing.Count == 0,
            "The README quotes text that is not in src/. Fix the quote, or add it to NotFromThePlugin with its source:\n"
            + string.Join("\n", missing));
    }

    [Fact]
    public void Every_known_outside_quote_is_still_in_the_readme()
    {
        var quotes = UserSectionQuotes().ToHashSet();

        Assert.All(NotFromThePlugin.Keys, quote => Assert.Contains(quote, quotes));
    }

    private static readonly HashSet<string> SourceExtensions = new(StringComparer.Ordinal) { ".cs", ".xaml", ".html" };

    private static readonly Lazy<string> PluginText = new(() => Normalise(string.Join("\n",
        Directory.EnumerateFiles(Path.Combine(Fixtures.RepoRoot, "src"), "*", SearchOption.AllDirectories)
            .Where(path => SourceExtensions.Contains(Path.GetExtension(path)))
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Select(File.ReadAllText))
        .Replace("\\n", " ")));

    /// <summary>Quoted phrases in prose above "For developers", leaving out code and HTML attributes.</summary>
    private static IEnumerable<string> UserSectionQuotes()
    {
        var readme = File.ReadAllText(Path.Combine(Fixtures.RepoRoot, "README.md"));
        var userSections = readme[..readme.IndexOf("## For developers", StringComparison.Ordinal)];
        var prose = Regex.Replace(userSections, "```.*?```", "", RegexOptions.Singleline);
        prose = Regex.Replace(prose, "`[^`]*`", "");
        prose = Regex.Replace(prose, "<[^>]+>", "");
        return Regex.Matches(prose, "\"([^\"\\n]+)\"").Select(m => m.Groups[1].Value).Distinct();
    }

    private static string Normalise(string text) => Regex.Replace(text, @"\s+", " ");
}
