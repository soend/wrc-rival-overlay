using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public sealed class ThemeChoiceTests
{
    [Theory]
    [InlineData(null, false, false)]
    [InlineData(null, true, true)]
    [InlineData("light", true, false)]
    [InlineData("light", false, false)]
    [InlineData("dark", false, true)]
    [InlineData("dark", true, true)]
    public void The_window_follows_windows_until_a_choice_is_saved(string? saved, bool windowsDark, bool dark)
    {
        Assert.Equal(dark, ThemeChoice.IsDark(saved, windowsDark));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("", true)]
    [InlineData("Dark", false)]
    [InlineData("sepia", true)]
    public void A_saved_choice_the_app_does_not_know_follows_windows(string saved, bool windowsDark)
    {
        Assert.Equal(windowsDark, ThemeChoice.IsDark(saved, windowsDark));
    }

    [Theory]
    [InlineData(null, false, "dark")]
    [InlineData(null, true, "light")]
    [InlineData("sepia", false, "dark")]
    public void A_click_away_from_windows_look_saves_the_other_look(string? saved, bool windowsDark, string after)
    {
        Assert.Equal(after, ThemeChoice.AfterSwitch(saved, windowsDark));
    }

    [Theory]
    [InlineData("dark", false)]
    [InlineData("light", true)]
    public void A_click_back_to_windows_look_saves_nothing_so_the_window_follows_windows_again(string saved, bool windowsDark)
    {
        Assert.Null(ThemeChoice.AfterSwitch(saved, windowsDark));
    }

    [Theory]
    [InlineData("dark", true, "light")]
    [InlineData("light", false, "dark")]
    public void A_choice_windows_has_since_caught_up_with_still_switches_to_the_other_look(string saved, bool windowsDark, string after)
    {
        Assert.Equal(after, ThemeChoice.AfterSwitch(saved, windowsDark));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData("light", false)]
    [InlineData("light", true)]
    [InlineData("dark", false)]
    [InlineData("dark", true)]
    public void Every_click_changes_the_look(string? saved, bool windowsDark)
    {
        var after = ThemeChoice.AfterSwitch(saved, windowsDark);

        Assert.NotEqual(ThemeChoice.IsDark(saved, windowsDark), ThemeChoice.IsDark(after, windowsDark));
    }
}
