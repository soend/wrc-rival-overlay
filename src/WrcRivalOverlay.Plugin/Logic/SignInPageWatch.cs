using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.Time;

namespace WrcRivalOverlay.Plugin.Logic
{
    /// <summary>A browser page in the sign-in window's profile, shown in the window or hidden.</summary>
    public interface ISignInPage
    {
        /// <summary>The page showing now, or null when there is none or it cannot be read.</summary>
        Uri? Source { get; }

        /// <summary>True once the Driver has closed the window. Always false for a hidden page.</summary>
        bool IsClosed { get; }

        void Navigate(string address);

        /// <summary>The profile's cookies for <see cref="SignInPageWatch.CookieUrl"/>.</summary>
        Task<IReadOnlyList<BrowserCookie>> GetCookiesAsync();

        /// <summary>Tells the Driver what is happening. Does nothing for a hidden page.</summary>
        void Say(string line);
    }

    /// <summary>
    /// Watches a sign-in page until it hands RaceNet a refresh token RaceNet accepts. It polls the page and its cookies
    /// once a second, lets <see cref="CookieWatch"/> pick a settled token, leaves the page while RaceNet is asked about
    /// it, and goes back to EA's sign-in page after a refusal. A silent run gives up when EA wants the password or
    /// nothing happens in time. Log lines start with <c>WebView2: </c> and carry host and path only, never the query.
    /// <para>Every await resumes on the caller's thread, which for WebView2 must be SimHub's UI thread.</para>
    /// </summary>
    public static class SignInPageWatch
    {
        /// <summary>What RaceNet's own Sign in button opens, read from the site's bundle.</summary>
        public const string SignInUrl =
            "https://accounts.ea.com/connect/auth?client_id=RACENET_1_JS_WEB_APP&response_type=code&redirect_uri=https://racenet.com/oauthCallback";

        public const string CookieUrl = "https://web-api.racenet.com";

        public static readonly TimeSpan Poll = TimeSpan.FromSeconds(1);

        /// <summary>How long silent renewal waits in all before giving up.</summary>
        public static readonly TimeSpan SilentTimeout = TimeSpan.FromSeconds(45);

        /// <summary>
        /// With a live EA session the redirects back to RaceNet take a few seconds. A page that stays on EA longer than
        /// this is asking for the password.
        /// </summary>
        public static readonly TimeSpan SilentOnEa = TimeSpan.FromSeconds(12);

        /// <summary>
        /// Runs until a token is accepted, the window closes, or, when <paramref name="silent"/>, EA wants the password
        /// or <see cref="SilentTimeout"/> passes. A silent run loads EA's sign-in page itself. The window's caller has
        /// loaded it already.
        /// </summary>
        public static async Task<BrowserOutcome> RunAsync(ISignInPage page, Func<string, Task<bool>> accept, bool silent,
            IClock clock, Action<string> log, CancellationToken cancellationToken)
        {
            if (silent)
                page.Navigate(SignInUrl);
            var watch = new CookieWatch();
            var started = clock.UtcNow;
            DateTimeOffset? onEaSince = null;
            while (true)
            {
                await clock.Delay(Poll, cancellationToken);
                if (page.IsClosed)
                    return BrowserOutcome.Closed;
                var now = clock.UtcNow;
                var source = page.Source;
                if (silent)
                {
                    if (now - started > SilentTimeout)
                        return BrowserOutcome.Failed("nothing signed RaceNet in within " + (int)SilentTimeout.TotalSeconds + " seconds, last page " + Describe(source));
                    onEaSince = IsEa(source) ? onEaSince ?? now : null;
                    if (onEaSince != null && now - onEaSince > SilentOnEa)
                        return BrowserOutcome.Failed("EA asks for the password, at " + Describe(source));
                }
                var cookies = await page.GetCookiesAsync();
                var token = watch.Observe(now, source, cookies);
                if (token == null)
                    continue;

                // Leave the RaceNet page, so it cannot renew the token while RaceNet is asked about it.
                page.Navigate(SignInPage.Blank);
                page.Say("Checking the sign-in with RaceNet.");
                if (await accept(token))
                    return BrowserOutcome.Done;
                watch.Reject(token);
                log("WebView2: RaceNet refused the profile's token. " + (silent ? "Waiting for another." : "Asking the Driver to sign in again."));
                page.Say("RaceNet did not take that sign-in. Sign in with your EA account again.");
                page.Navigate(SignInUrl);
            }
        }

        /// <summary>A page for the log: scheme, host and path, never the query, which can hold the OAuth code.</summary>
        public static string Describe(Uri? page) =>
            page == null ? "no page" : page.IsAbsoluteUri && (page.Scheme == Uri.UriSchemeHttps || page.Scheme == Uri.UriSchemeHttp)
                ? page.Scheme + "://" + page.Host + page.AbsolutePath
                : page.Scheme + ":";

        private static bool IsEa(Uri? page) =>
            page != null && (page.Host.Equals("ea.com", StringComparison.OrdinalIgnoreCase)
                             || page.Host.EndsWith(".ea.com", StringComparison.OrdinalIgnoreCase));
    }
}
