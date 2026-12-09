using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public sealed class PictureScaleTests
{
    [Theory]
    [InlineData("scale:1", 1)]
    [InlineData("scale:0.58", 0.58)]
    [InlineData("scale:0.667", 0.667)]
    public void A_scale_the_page_reports_is_read(string message, double scale)
    {
        Assert.True(PictureScale.TryRead(message, out var read));
        Assert.Equal(scale, read, 3);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("shown")]
    [InlineData("hidden")]
    [InlineData("scale:")]
    [InlineData("scale:big")]
    [InlineData("scale:0")]
    [InlineData("scale:-0.5")]
    [InlineData("scale:1.5")]
    [InlineData("scale:NaN")]
    [InlineData("scale:0,58")]
    [InlineData("Scale:0.5")]
    public void Anything_else_is_not_a_scale(string? message)
    {
        Assert.False(PictureScale.TryRead(message, out _));
    }

    [Fact]
    public void A_scale_a_rounding_step_over_one_counts_as_one()
    {
        Assert.True(PictureScale.TryRead("scale:1.0004", out var read));
        Assert.Equal(1, read);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0.995)]
    public void At_actual_size_the_line_says_so(double scale)
    {
        Assert.Equal("Actual size. One pixel here is one pixel of a 1920 by 1080 stream.", PictureScale.Line(scale));
    }

    [Theory]
    [InlineData(0.58, "58%")]
    [InlineData(0.704, "70%")]
    [InlineData(0.994, "99%")]
    [InlineData(0.001, "1%")]
    public void Below_actual_size_the_line_gives_the_percent_and_the_way_to_actual_size(double scale, string percent)
    {
        Assert.Equal("Shown at " + percent + " of its size on stream. Make the window bigger to see it at actual size.",
            PictureScale.Line(scale));
    }
}
