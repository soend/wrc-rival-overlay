using System;

namespace WrcRivalOverlay.Host
{
    /// <summary>Where the RaceNet sign-in stands.</summary>
    public enum SignInPhase
    {
        SignedOut,

        /// <summary>Testing a stored or rotated token with RaceNet.</summary>
        Checking,

        /// <summary>The sign-in window is open.</summary>
        WaitingForWindow,

        SignedIn,

        /// <summary>The token is kept, but RaceNet could not be reached or answered oddly. Retrying on the schedule.</summary>
        Retrying,

        /// <summary>RaceNet refused the token, and the window's profile is being asked for a new one out of sight.</summary>
        RenewingSilently,

        /// <summary>Only the Driver can fix it, by signing in through the window.</summary>
        NeedsSignIn,
    }

    /// <summary>The settings screen's line about the RaceNet sign-in.</summary>
    public static class SignInText
    {
        public const string DefaultAccountName = "Driver";

        public const string NotSignedIn = "Not signed in. Use Sign in to RaceNet.";

        /// <summary>How the line for <see cref="SignInPhase.NeedsSignIn"/> starts. The reason follows it.</summary>
        public const string SignInAgainPrefix = "Sign in again: ";

        /// <param name="reason">Why the phase was entered, without a final full stop. Never contains a token.</param>
        /// <param name="retryIn">For <see cref="SignInPhase.Retrying"/>, the wait until the next try.</param>
        public static string Describe(SignInPhase phase, string? accountName, string? reason = null, TimeSpan? retryIn = null) =>
            phase switch
            {
                SignInPhase.SignedOut => reason == null ? NotSignedIn : NotSignedIn + " " + Sentence(reason),
                SignInPhase.Checking => "Checking the sign-in with RaceNet.",
                SignInPhase.WaitingForWindow => "Sign in with your EA account in the window that opened. It closes by itself when RaceNet is signed in.",
                SignInPhase.SignedIn => accountName == null
                    ? "Signed in. RaceNet gave no account name, so your row reads \"" + DefaultAccountName + "\" until a board lists you."
                    : $"Signed in as {accountName}.",
                SignInPhase.Retrying => "Signed in, but the last renewal failed: " + Sentence(reason ?? "no details")
                                        + (retryIn == null ? "" : " Trying again in " + Minutes(retryIn.Value) + "."),
                SignInPhase.RenewingSilently => "The RaceNet sign-in ran out. Renewing it through the sign-in window's profile, out of sight.",
                _ => SignInAgainPrefix + Sentence(reason ?? "RaceNet did not accept the token"),
            };

        private static string Sentence(string text) => text.TrimEnd('.') + ".";

        private static string Minutes(TimeSpan wait)
        {
            var minutes = Math.Max(1, (int)Math.Round(wait.TotalMinutes));
            return minutes == 1 ? "a minute" : minutes + " minutes";
        }
    }
}
