using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

public class AccountNameTests
{
    [Theory]
    [InlineData("""{"displayName":"Driver","id":1}""", "Driver")]
    [InlineData("""{"data":{"DisplayName":" Driver "}}""", "Driver")]
    [InlineData("""{"personaName":"Driver"}""", "Driver")]
    [InlineData("""{"displayName":"","name":"Driver"}""", "Driver")]
    [InlineData("""{"displayName":5}""", null)]
    [InlineData("""["Driver"]""", null)]
    [InlineData("not json", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Finds_the_name_where_an_identity_answer_would_keep_it(string? body, string? name)
    {
        Assert.Equal(name, AccountName.From(body));
    }
}
