using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

public class RefreshTokenExpiryTests
{
    [Fact]
    public void Reads_exp_from_the_middle_of_the_token()
    {
        var exp = new DateTimeOffset(2026, 11, 30, 9, 15, 0, TimeSpan.Zero);
        Assert.Equal(exp, RefreshTokenExpiry.Of(FakeJwt.Expiring(exp)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("fake-refresh-1")]
    [InlineData("a.b")]
    [InlineData("a.!!!.c")]
    [InlineData("a.bm90IGpzb24.c")]
    public void Gives_nothing_for_a_token_without_a_readable_exp(string? token)
    {
        Assert.Null(RefreshTokenExpiry.Of(token));
    }

    [Fact]
    public void Gives_nothing_for_a_payload_without_exp()
    {
        var payload = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("{\"notexp\":1}")).TrimEnd('=');
        Assert.Null(RefreshTokenExpiry.Of("fake-header." + payload + ".fake-signature"));
    }
}
