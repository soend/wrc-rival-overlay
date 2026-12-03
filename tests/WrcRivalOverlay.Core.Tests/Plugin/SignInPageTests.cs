using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

public class SignInPageTests
{
    [Theory]
    [InlineData("https://accounts.ea.com/connect/auth?client_id=RACENET_1_JS_WEB_APP")]
    [InlineData("https://racenet.com/oauthCallback?code=fake-code")]
    [InlineData("about:blank")]
    public void Loads_https_pages_and_the_blank_page(string address) => Assert.True(SignInPage.MayLoad(address));

    [Theory]
    [InlineData("http://racenet.com/")]
    [InlineData("file:///C:/Users/driver/signin.html")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ms-settings:privacy")]
    [InlineData("racenet.com")]
    [InlineData("")]
    [InlineData(null)]
    public void Refuses_everything_else(string? address) => Assert.False(SignInPage.MayLoad(address));

    [Fact]
    public void The_address_line_names_the_host_and_leaves_out_the_oauth_code()
    {
        var line = SignInPage.AddressLine(new Uri("https://racenet.com/oauthCallback?code=fake-code"));

        Assert.Equal("This page is from racenet.com.", line);
    }

    [Fact]
    public void A_lookalike_host_shows_in_its_punycode_form()
    {
        var line = SignInPage.AddressLine(new Uri("https://signin.e\u0430.com/login"));

        Assert.Equal("This page is from signin.xn--e-8sb.com.", line);
    }

    [Theory]
    [InlineData("about:blank")]
    [InlineData("http://racenet.com/")]
    public void Pages_that_are_not_https_show_as_no_page(string address) =>
        Assert.Equal("No page is showing.", SignInPage.AddressLine(new Uri(address)));

    [Fact]
    public void No_page_at_all_shows_as_no_page() => Assert.Equal("No page is showing.", SignInPage.AddressLine(null));
}
