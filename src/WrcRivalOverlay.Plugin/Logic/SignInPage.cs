using System;

namespace WrcRivalOverlay.Plugin.Logic
{
    /// <summary>
    /// What the sign-in window may load and what it tells the Driver about the page it shows. The window has no
    /// address bar, so the host is written above the page for the Driver to check before typing a password.
    /// </summary>
    public static class SignInPage
    {
        public const string Blank = "about:blank";

        /// <summary>
        /// HTTPS pages, and the blank page the window parks on while RaceNet checks a token. Everything else is
        /// refused: plain HTTP, files, and schemes that would hand the address to another program.
        /// </summary>
        public static bool MayLoad(string? address)
        {
            if (string.IsNullOrWhiteSpace(address))
                return false;
            if (string.Equals(address!.Trim(), Blank, StringComparison.OrdinalIgnoreCase))
                return true;
            return Uri.TryCreate(address, UriKind.Absolute, out var page) && page.Scheme == Uri.UriSchemeHttps && page.Host.Length > 0;
        }

        /// <summary>The line above the page: the host only, never the path or the query, which holds the OAuth code.</summary>
        public static string AddressLine(Uri? page) =>
            page != null && page.IsAbsoluteUri && page.Scheme == Uri.UriSchemeHttps && page.Host.Length > 0
                ? "This page is from " + page.IdnHost + "."
                : "No page is showing.";
    }
}
