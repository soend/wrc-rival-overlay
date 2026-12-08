using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.Core.Tests.Host;

/// <summary>
/// The app shows the settings in the plugin's words through <see cref="SettingsTexts"/>, while the plugin's screen keeps
/// them as literals. These tests keep the two copies the same and the class free of texts nobody shows.
/// </summary>
public class SettingsTextsTests
{
    private static readonly string PluginFolder = Path.Combine(Fixtures.RepoRoot, "src", "WrcRivalOverlay.Plugin");

    /// <summary>The attributes whose values the screen shows, or opens for a link.</summary>
    private static readonly HashSet<string> ShownAttributes = new(StringComparer.Ordinal)
    {
        "Text", "Header", "NavigateUri", "ToolTip", "Content", "Title",
    };

    private static readonly string AppViewsFolder = Path.Combine(Fixtures.RepoRoot, "src", "WrcRivalOverlay.App", "Views");

    /// <summary>Texts the plugin's screen shows through a method of <see cref="SettingsTexts"/>, with the call it makes.</summary>
    private static readonly Dictionary<string, string> ShownThroughMethod = new(StringComparer.Ordinal)
    {
        [nameof(SettingsTexts.ClubsFailedPrefix)] = "SettingsTexts.ClubsFailed(",
    };

    [Fact]
    public void Every_text_is_on_the_plugins_screen_word_for_word()
    {
        var shown = PluginXamlTexts();
        var literals = PluginCodeLiterals();
        var code = PluginCode();

        var missing = Texts()
            .Where(text => !shown.Contains(Normalise(text.Value)) && !literals.Contains(text.Value)
                && !(ShownThroughMethod.TryGetValue(text.Name, out var call) && code.Contains(call, StringComparison.Ordinal)))
            .Select(text => text.Name + ": " + text.Value)
            .ToList();

        Assert.True(missing.Count == 0,
            "These SettingsTexts are not on the plugin's screen. Change both hosts' wording together:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void Every_text_is_used_by_the_apps_window()
    {
        var views = string.Join("\n", Directory.EnumerateFiles(AppViewsFolder, "*.xaml*").Select(File.ReadAllText));

        // A constant may also be used by a method of SettingsTexts itself, such as the prefix of a line it builds.
        var own = File.ReadAllText(Path.Combine(Fixtures.RepoRoot, "src", "WrcRivalOverlay.Host", "SettingsTexts.cs"));

        var unused = Texts()
            .Where(text => !Regex.IsMatch(views, @"SettingsTexts\." + text.Name + @"\b")
                && Regex.Count(own, @"\b" + text.Name + @"\b") < 2)
            .Select(text => text.Name)
            .ToList();

        Assert.True(unused.Count == 0, "These SettingsTexts are not used by the app: " + string.Join(", ", unused));
    }

    [Fact]
    public void The_texts_are_found_in_the_screens_text_and_not_by_chance()
    {
        var shown = PluginXamlTexts();

        Assert.Contains(SettingsTexts.RivalsPerSideHelp, shown);
        Assert.Contains(SettingsTexts.LoadMyClubs, shown);
        Assert.DoesNotContain(SettingsTexts.RivalsPerSideHelp + " More.", shown);
        Assert.Contains("SettingsTexts.ClubsFailed(result.Error)", PluginCode());
        Assert.Contains("SettingsTexts.ClubsFailed(ex.Message)", PluginCode());
        Assert.DoesNotContain(SettingsTexts.ClubsFailedPrefix, PluginCodeLiterals());
    }

    [Fact]
    public void Control_names_on_the_plugins_screen_do_not_count_as_texts()
    {
        var shown = PluginXamlTexts();

        // x:Name="SettingsPanel" and x:Name="PinnedClub" are on the screen, but only as names, never as words it shows.
        Assert.DoesNotContain("SettingsPanel", shown);
        Assert.DoesNotContain("PinnedClub", shown);
    }

    [Theory]
    [InlineData("the request timed out", "Could not load the clubs: the request timed out.")]
    [InlineData("RaceNet said no.", "Could not load the clubs: RaceNet said no.")]
    [InlineData("odd reason...", "Could not load the clubs: odd reason.")]
    [InlineData(null, "Could not load the clubs: no details.")]
    [InlineData("  ", "Could not load the clubs: no details.")]
    [InlineData("...", "Could not load the clubs: no details.")]
    public void A_failed_club_load_ends_with_one_full_stop(string? reason, string line)
    {
        Assert.Equal(line, SettingsTexts.ClubsFailed(reason));
    }

    private static IEnumerable<(string Name, string Value)> Texts() =>
        typeof(SettingsTexts).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (field.Name, (string)field.GetRawConstantValue()!));

    /// <summary>
    /// The values of the attributes that show words, and every run of text, in the plugin's screen, with white space
    /// collapsed. Names such as <c>x:Name="Corner"</c> are left out: they would match a label the screen no longer shows.
    /// A run after a link starts with the full stop that ends the link's sentence, which is left off.
    /// </summary>
    private static HashSet<string> PluginXamlTexts()
    {
        var xaml = XDocument.Load(Path.Combine(PluginFolder, "SettingsControl.xaml"));
        var attributes = xaml.Descendants().SelectMany(element => element.Attributes())
            .Where(attribute => attribute.Name.Namespace == XNamespace.None && ShownAttributes.Contains(attribute.Name.LocalName))
            .Select(attribute => Normalise(attribute.Value));
        var runs = xaml.DescendantNodes().OfType<XText>().Select(text => Normalise(Normalise(text.Value).TrimStart('.')));
        return attributes.Concat(runs).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The string literals in the screen's code-behind, which holds the choices and the club lines.</summary>
    private static HashSet<string> PluginCodeLiterals()
    {
        var code = PluginCode();
        return Regex.Matches(code, "\"((?:[^\"\\\\]|\\\\.)*)\"").Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
    }

    private static string PluginCode() => File.ReadAllText(Path.Combine(PluginFolder, "SettingsControl.xaml.cs"));

    private static string Normalise(string text) => Regex.Replace(text, @"\s+", " ").Trim();
}
