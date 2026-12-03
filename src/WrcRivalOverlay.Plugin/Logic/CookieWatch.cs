using System;
using System.Collections.Generic;
using System.Linq;

namespace WrcRivalOverlay.Plugin.Logic
{
    /// <summary>One cookie as the sign-in window's browser profile lists it.</summary>
    public sealed class BrowserCookie
    {
        public BrowserCookie(string name, string value, string domain, DateTimeOffset? expires)
        {
            Name = name;
            Value = value;
            Domain = domain;
            Expires = expires;
        }

        public string Name { get; }

        public string Value { get; }

        public string Domain { get; }

        /// <summary>Null for a session cookie.</summary>
        public DateTimeOffset? Expires { get; }
    }

    /// <summary>
    /// Decides when the sign-in window has a RaceNet refresh token worth taking. The window polls its profile's cookies
    /// and the page it shows, and hands both here. A token is taken once racenet.com itself is showing, past the OAuth
    /// callback, and the same refresh cookie has stayed put for <see cref="Settle"/>. The RaceNet page renews its token
    /// on load, so taking one mid-change would hand over a token the page is about to replace.
    /// </summary>
    public sealed class CookieWatch
    {
        public static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);

        private readonly HashSet<string> _rejected = new HashSet<string>(StringComparer.Ordinal);
        private string? _candidate;
        private DateTimeOffset _since;

        /// <summary>Never offer this token again, because RaceNet refused it or the plugin already uses it.</summary>
        public void Reject(string token)
        {
            _rejected.Add(token);
            if (_candidate == token)
                _candidate = null;
        }

        /// <summary>Returns a refresh token once it is settled on a signed-in racenet.com page, otherwise null.</summary>
        public string? Observe(DateTimeOffset now, Uri? page, IEnumerable<BrowserCookie> cookies)
        {
            if (!IsRaceNetPage(page))
            {
                _candidate = null;
                return null;
            }
            var token = Pick(cookies, now, _rejected);
            if (token == null)
            {
                _candidate = null;
                return null;
            }
            if (token != _candidate)
            {
                _candidate = token;
                _since = now;
                return null;
            }
            return now - _since >= Settle ? token : null;
        }

        /// <summary>racenet.com over HTTPS, but not the OAuth callback, where the page is still exchanging the code.</summary>
        public static bool IsRaceNetPage(Uri? page) =>
            page != null && page.IsAbsoluteUri && page.Scheme == Uri.UriSchemeHttps
            && (page.Host.Equals("racenet.com", StringComparison.OrdinalIgnoreCase) || page.Host.Equals("www.racenet.com", StringComparison.OrdinalIgnoreCase))
            && !page.AbsolutePath.StartsWith("/oauthCallback", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The <c>RACENET-REFRESH-TOKEN</c> cookie of web-api.racenet.com that is still alive and not rejected. With
        /// several, the one that lasts longest.
        /// </summary>
        public static string? Pick(IEnumerable<BrowserCookie> cookies, DateTimeOffset now, ICollection<string>? rejected = null) =>
            cookies
                .Where(c => c.Name == RaceNetTokenProvider.CookieName && IsRaceNetApi(c.Domain) && (c.Expires == null || c.Expires > now))
                .Select(c => (Token: RaceNetTokenProvider.Clean(c.Value), c.Expires))
                .Where(c => c.Token != null && (rejected == null || !rejected.Contains(c.Token)))
                .Select(c => (c.Token, c.Expires, Exp: RefreshTokenExpiry.Of(c.Token)))
                .Where(c => c.Exp == null || c.Exp > now)
                .OrderByDescending(c => c.Exp ?? DateTimeOffset.MinValue)
                .ThenByDescending(c => c.Expires ?? DateTimeOffset.MaxValue)
                .Select(c => c.Token)
                .FirstOrDefault();

        private static bool IsRaceNetApi(string domain)
        {
            var host = domain.Trim().TrimStart('.');
            return host.Equals("web-api.racenet.com", StringComparison.OrdinalIgnoreCase) || host.Equals("racenet.com", StringComparison.OrdinalIgnoreCase);
        }
    }
}
