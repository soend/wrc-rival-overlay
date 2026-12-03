using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

public class SignInTextTests
{
    [Theory]
    [InlineData(SignInPhase.SignedOut, null, null, null, "Not signed in. Use Sign in to RaceNet below.")]
    [InlineData(SignInPhase.SignedOut, null, "Signed out, but the cookies could not be cleared", null,
        "Not signed in. Use Sign in to RaceNet below. Signed out, but the cookies could not be cleared.")]
    [InlineData(SignInPhase.Checking, null, null, null, "Checking the sign-in with RaceNet.")]
    [InlineData(SignInPhase.SignedIn, "Driver", null, null, "Signed in as Driver.")]
    [InlineData(SignInPhase.SignedIn, null, null, null, "Signed in. RaceNet gave no account name, so your row reads \"Driver\" until a board lists you.")]
    [InlineData(SignInPhase.Retrying, "Driver", "RaceNet answered 502 to the sign-in renewal", 5.0,
        "Signed in, but the last renewal failed: RaceNet answered 502 to the sign-in renewal. Trying again in 5 minutes.")]
    [InlineData(SignInPhase.Retrying, "Driver", "no network.", 1.0, "Signed in, but the last renewal failed: no network. Trying again in a minute.")]
    [InlineData(SignInPhase.NeedsSignIn, "Driver", "RaceNet did not accept the token", null, "Sign in again: RaceNet did not accept the token.")]
    public void Describes_each_phase(SignInPhase phase, string? name, string? reason, double? retryMinutes, string line)
    {
        Assert.Equal(line, SignInText.Describe(phase, name, reason, retryMinutes == null ? null : TimeSpan.FromMinutes(retryMinutes.Value)));
    }

    [Fact]
    public void Every_phase_has_a_line()
    {
        foreach (var phase in Enum.GetValues<SignInPhase>())
            Assert.False(string.IsNullOrWhiteSpace(SignInText.Describe(phase, null)));
    }
}
