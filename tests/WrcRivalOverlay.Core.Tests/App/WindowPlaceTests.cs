using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

/// <summary>Where the window opens: where it was last time, unless that place is no longer on a screen.</summary>
public sealed class WindowPlaceTests
{
    private static readonly WindowBounds Primary = new(0, 0, 1920, 1040);
    private static readonly WindowBounds LeftScreen = new(-1280, 0, 1280, 984);

    private static AppSettings Saved(double left, double top, double width, double height) => new()
    {
        WindowLeft = left,
        WindowTop = top,
        WindowWidth = width,
        WindowHeight = height,
    };

    [Fact]
    public void Nothing_saved_gives_no_place()
    {
        Assert.Null(WindowPlace.Fit(new AppSettings(), new[] { Primary }));
    }

    [Fact]
    public void A_place_on_a_screen_is_kept()
    {
        var place = WindowPlace.Fit(Saved(200, 100, 900, 640), new[] { Primary });

        Assert.Equal(new WindowBounds(200, 100, 900, 640), place);
    }

    [Fact]
    public void A_place_on_a_second_screen_left_of_the_first_is_kept()
    {
        var place = WindowPlace.Fit(Saved(-1100, 50, 900, 640), new[] { Primary, LeftScreen });

        Assert.Equal(new WindowBounds(-1100, 50, 900, 640), place);
    }

    [Fact]
    public void A_place_on_a_screen_that_is_gone_moves_to_the_middle_of_the_first_screen()
    {
        var place = WindowPlace.Fit(Saved(-1100, 50, 900, 640), new[] { Primary });

        Assert.Equal(new WindowBounds(510, 200, 900, 640), place);
    }

    [Fact]
    public void A_window_whose_title_bar_is_above_every_screen_moves()
    {
        var place = WindowPlace.Fit(Saved(200, -500, 900, 640), new[] { Primary });

        Assert.Equal(new WindowBounds(510, 200, 900, 640), place);
    }

    [Fact]
    public void A_window_with_only_a_sliver_of_title_bar_on_screen_moves()
    {
        var place = WindowPlace.Fit(Saved(1880, 100, 900, 640), new[] { Primary });

        Assert.Equal(new WindowBounds(510, 200, 900, 640), place);
    }

    [Fact]
    public void A_window_bigger_than_the_screen_it_moves_to_shrinks_to_fit()
    {
        var place = WindowPlace.Fit(Saved(5000, 100, 2500, 1400), new[] { Primary });

        Assert.Equal(new WindowBounds(0, 0, 1920, 1040), place);
    }

    [Fact]
    public void A_size_below_the_smallest_grows_to_it()
    {
        var place = WindowPlace.Fit(Saved(200, 100, 10, 10), new[] { Primary }, minWidth: 640, minHeight: 480);

        Assert.Equal(new WindowBounds(200, 100, 640, 480), place);
    }

    [Fact]
    public void Without_any_screen_the_saved_place_is_not_used()
    {
        Assert.Null(WindowPlace.Fit(Saved(200, 100, 900, 640), Array.Empty<WindowBounds>()));
    }
}
