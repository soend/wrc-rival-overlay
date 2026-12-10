using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.Core.Tests.Host;

public sealed class RunStartTests
{
    [Fact]
    public void It_is_taken_once()
    {
        var start = new RunStart();

        Assert.True(start.Take());
        Assert.False(start.Take());
        Assert.False(start.Take());
    }

    [Fact]
    public void Each_run_has_its_own()
    {
        var first = new RunStart();
        first.Take();

        Assert.True(new RunStart().Take());
    }
}
