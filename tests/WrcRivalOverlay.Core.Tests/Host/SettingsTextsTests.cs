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

    private static readonly string AppViewsFolder = Path.Combine(Fixtures.RepoRoot, "src", "WrcRivalOverlay.App", "Views");

    [Fact]
    public void Every_text_is_on_the_plugins_screen_word_for_word()
    {
        var shown = PluginXamlTexts();
        var literals = PluginCodeLiterals();

        var missing = Texts()
            .Where(text => !shown.Contains(Normalise(text.Value)) && !literals.Contains(text.Value))
            .Select(text => text.Name + ": " + text.Value)
            .ToList();

        Assert.True(missing.Count == 0,
            "These SettingsTexts are not on the plugin's screen. Change both hosts' wording together:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void Every_text_is_used_by_the_apps_window()
    {
        var views = string.Join("\n", Directory.EnumerateFiles(AppViewsFolder, "*.xaml*").Select(File.ReadAllText));

        var unused = Texts()
            .Where(text => !Regex.IsMatch(views, @"SettingsTexts\." + text.Name + @"\b"))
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
        Assert.Contains(SettingsTexts.ClubsFailedPrefix, PluginCodeLiterals());
    }

    private static IEnumerable<(string Name, string Value)> Texts() =>
        typeof(SettingsTexts).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (field.Name, (string)field.GetRawConstantValue()!));

    /// <summary>
    /// Every attribute value and every run of text in the plugin's screen, with white space collapsed. A run after a
    /// link starts with the full stop that ends the link's sentence, which is left off.
    /// </summary>
    private static HashSet<string> PluginXamlTexts()
    {
        var xaml = XDocument.Load(Path.Combine(PluginFolder, "SettingsControl.xaml"));
        var attributes = xaml.Descendants().SelectMany(element => element.Attributes()).Select(attribute => Normalise(attribute.Value));
        var runs = xaml.DescendantNodes().OfType<XText>().Select(text => Normalise(Normalise(text.Value).TrimStart('.')));
        return attributes.Concat(runs).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The string literals in the screen's code-behind, which holds the choices and the club lines.</summary>
    private static HashSet<string> PluginCodeLiterals()
    {
        var code = File.ReadAllText(Path.Combine(PluginFolder, "SettingsControl.xaml.cs"));
        return Regex.Matches(code, "\"((?:[^\"\\\\]|\\\\.)*)\"").Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
    }

    private static string Normalise(string text) => Regex.Replace(text, @"\s+", " ").Trim();
}
