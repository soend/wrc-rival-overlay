using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Time;

namespace WrcRivalOverlay.Host
{
    /// <summary>Why a renewal failed.</summary>
    public enum RenewalFailure
    {
        None,

        /// <summary>There is no refresh token to renew with.</summary>
        NoToken,

        /// <summary>RaceNet refused the refresh token, usually because it has lapsed. Only a new sign-in helps.</summary>
        Refused,

        /// <summary>RaceNet could not be reached. Trying again later may work.</summary>
        Unreachable,

        /// <summary>RaceNet answered with an error status or an answer that does not read. Trying again later may work.</summary>
        BadAnswer,
    }

    /// <summary>The outcome of one renewal: an access token, or why there is none.</summary>
    public sealed class Renewal
    {
        private Renewal(string? accessToken, RenewalFailure failure, string? error)
        {
            AccessToken = accessToken;
            Failure = failure;
            Error = error;
        }

        /// <summary>Null when the renewal failed, and when a newer sign-in made meanwhile has no access token yet.</summary>
        public string? AccessToken { get; }

        public RenewalFailure Failure { get; }

        /// <summary>Why it failed, never containing a token. Null after a good renewal.</summary>
        public string? Error { get; }

        internal static Renewal Got(string? accessToken) => new Renewal(accessToken, RenewalFailure.None, null);

        internal static Renewal Failed(RenewalFailure failure, string error) => new Renewal(null, failure, error);
    }

    /// <summary>
    /// Access tokens from the RaceNet refresh token read from the sign-in window, renewed at
    /// <c>identity/refresh-auth</c> the way the RaceNet site does it. The refresh token is held in memory here.
    /// <see cref="SignInSession"/> stores it encrypted through <see cref="RefreshTokenRotated"/>, and hands its tokens
    /// to the RaceNet client. No token ever goes into an error message or a log line.
    /// </summary>
    [SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
        Justification = "The only disposable field is a SemaphoreSlim. It has nothing to free unless something reads AvailableWaitHandle, and nothing does.")]
    public sealed class RaceNetTokenProvider
    {
        public static readonly Uri RefreshUri = new Uri(HttpRaceNetTransport.BaseAddress, "identity/refresh-auth");

        /// <summary>What the RaceNet site's Log out button posts to, read from the site's bundle.</summary>
        public static readonly Uri LogoutUri = new Uri(HttpRaceNetTransport.BaseAddress, "identity/logout");

        public const string CookieName = "RACENET-REFRESH-TOKEN";

        // Signing out must not hang on a RaceNet that does not answer.
        private static readonly TimeSpan LogoutTimeout = TimeSpan.FromSeconds(10);

        private const string RefreshBody =
            "{\"clientId\":\"RACENET_1_JS_WEB_APP\",\"grantType\":\"refresh_token\",\"redirectUri\":\"https://racenet.com/oauthCallback\"}";

        // Renew a little before RaceNet says the access token runs out, so it never lapses in the middle of a stage.
        private static readonly TimeSpan RenewBefore = TimeSpan.FromMinutes(5);

        // RaceNet's one recorded answer gave four hours. If an answer leaves the lifetime out, assume one hour.
        private static readonly TimeSpan AssumedLifetime = TimeSpan.FromHours(1);

        private readonly HttpClient _http;
        private readonly IClock _clock;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private bool _held;
        private readonly object _lock = new object();
        private string? _refreshToken;
        private string? _accessToken;
        private DateTimeOffset _expiresAt;
        private int _generation;

        /// <param name="http">
        /// Must not add cookies of its own. In the plugin it is built on a handler with <c>UseCookies</c> off, so the
        /// cookie header set here is the one sent.
        /// </param>
        public RaceNetTokenProvider(HttpClient http, IClock clock)
        {
            _http = http;
            _clock = clock;
        }

        /// <summary>Raised with the new refresh token each time RaceNet rotates it.</summary>
        public event Action<string>? RefreshTokenRotated;

        public bool HasRefreshToken
        {
            get
            {
                lock (_lock)
                    return _refreshToken != null;
            }
        }

        /// <summary>Whether an access token is held, so a failure reported earlier has since been put right.</summary>
        public bool HoldsAccessToken
        {
            get
            {
                lock (_lock)
                    return _accessToken != null;
            }
        }

        /// <summary>The refresh token in use, for storing it. Never log it.</summary>
        internal string? CurrentRefreshToken
        {
            get
            {
                lock (_lock)
                    return _refreshToken;
            }
        }

        /// <summary>Takes a refresh token and drops any access token from the previous one. Null or blank signs out.</summary>
        public void SetRefreshToken(string? token)
        {
            lock (_lock)
            {
                _refreshToken = Clean(token);
                _accessToken = null;
                _generation++;
            }
        }

        /// <summary>
        /// Tells RaceNet the sign-in is over, the way the site's Log out button does, then forgets both tokens whatever
        /// RaceNet answered. Returns null when RaceNet took it or there was no token, otherwise why RaceNet was not told.
        /// The site sends the refresh cookie. The access token goes along too when one is held, in case RaceNet wants it.
        /// </summary>
        public async Task<string?> SignOutAsync(CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                string? refreshToken, accessToken;
                lock (_lock)
                {
                    refreshToken = _refreshToken;
                    accessToken = _accessToken;
                    _refreshToken = null;
                    _accessToken = null;
                    _generation++;
                }
                if (refreshToken == null)
                    return null;

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(LogoutTimeout);
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Post, LogoutUri)
                    {
                        Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                    };
                    request.Headers.TryAddWithoutValidation("Cookie", CookieName + "=" + refreshToken);
                    request.Headers.TryAddWithoutValidation("Origin", "https://racenet.com");
                    request.Headers.TryAddWithoutValidation("Referer", "https://racenet.com/");
                    if (accessToken != null)
                        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + accessToken);
                    using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
                    var status = (int)response.StatusCode;
                    return status >= 200 && status <= 299 ? null : $"RaceNet answered {status} to the sign-out";
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException || e is System.IO.IOException)
                {
                    return "RaceNet could not be reached to sign out (" + e.GetType().Name + ")";
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Renews once with a candidate refresh token from the sign-in window, and uses it only if RaceNet
        /// accepts it. A refused candidate leaves the current sign-in as it was and raises no event. Returns null when
        /// the candidate was taken, otherwise the reason it was not.
        /// </summary>
        public async Task<string?> TryAdoptAsync(string? candidate, CancellationToken cancellationToken)
        {
            var token = Clean(candidate);
            if (token == null)
                return "That does not look like a RaceNet refresh token";
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            string adopted;
            try
            {
                RefreshResult result;
                try
                {
                    result = await RefreshAsync(token, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException || e is System.IO.IOException)
                {
                    return Unreachable(e);
                }
                if (result.Error != null)
                    return result.Error;
                lock (_lock)
                {
                    adopted = _refreshToken = result.RefreshToken ?? token;
                    _accessToken = result.AccessToken;
                    _expiresAt = _clock.UtcNow + (result.Lifetime ?? AssumedLifetime);
                    _generation++;
                }
            }
            finally
            {
                _gate.Release();
            }
            // Announced even when RaceNet sent no new token, so the adopted one gets stored.
            RefreshTokenRotated?.Invoke(adopted);
            return null;
        }

        /// <summary>
        /// Stops renewals for the hand-over: waits until a renewal, sign-in or sign-out under way has finished, its new
        /// token announced, and makes every renewal after it answer with no token and no call to RaceNet until
        /// <see cref="Unhold"/>.
        /// </summary>
        internal async Task HoldAsync()
        {
            lock (_lock)
                _held = true;
            await _gate.WaitAsync().ConfigureAwait(false);
            _gate.Release();
        }

        /// <summary>Lets renewals run again after <see cref="HoldAsync"/>.</summary>
        internal void Unhold()
        {
            lock (_lock)
                _held = false;
        }

        /// <summary>The access token held while it has a while to run, otherwise a renewal.</summary>
        public async Task<Renewal> GetAsync(CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                if (_accessToken != null && _clock.UtcNow < _expiresAt - RenewBefore)
                    return Renewal.Got(_accessToken);
            }
            return await RenewAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Renews the access token with the refresh token held, unless another call has just done so.</summary>
        public async Task<Renewal> RenewAsync(CancellationToken cancellationToken)
        {
            int generation;
            string? stale;
            lock (_lock)
            {
                generation = _generation;
                stale = _accessToken;
            }
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                string? refreshToken;
                lock (_lock)
                {
                    // The other host has the sign-in. Checked under the gate, so nothing renews once HoldAsync ends.
                    if (_held)
                        return Renewal.Got(null);
                    // Someone else renewed while this call waited for the gate.
                    if (_accessToken != null && _accessToken != stale && _generation == generation)
                        return Renewal.Got(_accessToken);
                    refreshToken = _refreshToken;
                }
                if (refreshToken == null)
                    return Fail(RenewalFailure.NoToken, "Not signed in to RaceNet");

                RefreshResult result;
                try
                {
                    result = await RefreshAsync(refreshToken, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException || e is System.IO.IOException)
                {
                    return Fail(RenewalFailure.Unreachable, Unreachable(e));
                }
                if (result.Error != null)
                    return Fail(result.Failure, result.Error);

                string? rotated = null;
                lock (_lock)
                {
                    // A new sign-in was made meanwhile. That one wins.
                    if (_generation != generation)
                        return Renewal.Got(_accessToken);
                    _accessToken = result.AccessToken;
                    _expiresAt = _clock.UtcNow + (result.Lifetime ?? AssumedLifetime);
                    if (result.RefreshToken != null && result.RefreshToken != _refreshToken)
                        rotated = _refreshToken = result.RefreshToken;
                }
                if (rotated != null)
                    RefreshTokenRotated?.Invoke(rotated);
                return Renewal.Got(result.AccessToken);
            }
            finally
            {
                _gate.Release();
            }
        }

        private static string Unreachable(Exception e) =>
            "RaceNet could not be reached to renew the sign-in (" + e.GetType().Name + ")";

        private Renewal Fail(RenewalFailure failure, string reason)
        {
            lock (_lock)
                _accessToken = null;
            return Renewal.Failed(failure, reason);
        }

        private async Task<RefreshResult> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, RefreshUri)
            {
                Content = new StringContent(RefreshBody, Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("Cookie", CookieName + "=" + refreshToken);
            request.Headers.TryAddWithoutValidation("Origin", "https://racenet.com");
            request.Headers.TryAddWithoutValidation("Referer", "https://racenet.com/");
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            var body = response.Content == null ? null : await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            // RaceNet answers 204 with no body when it does not accept the refresh token, for instance once it has lapsed.
            if (status == 204 || status == 401 || status == 403)
                return RefreshResult.Failed(RenewalFailure.Refused, "RaceNet did not accept the token");
            if (status < 200 || status > 299)
                return RefreshResult.Failed(RenewalFailure.BadAnswer, $"RaceNet answered {status} to the sign-in renewal");

            JObject? json = null;
            try
            {
                json = string.IsNullOrWhiteSpace(body) ? null : JObject.Parse(body!);
            }
            catch (JsonException)
            {
            }
            var access = Text(json?["access_token"]);
            if (access == null)
                return RefreshResult.Failed(RenewalFailure.BadAnswer, "RaceNet's sign-in renewal had no access token in it");

            var refresh = Text(json?["refresh_token"]) ?? FromSetCookie(response);
            TimeSpan? lifetime = null;
            if (json?["expires_in"] is JValue value && value.Type is JTokenType.Integer or JTokenType.Float)
            {
                var seconds = value.Value<double>();
                if (seconds > 0)
                    lifetime = TimeSpan.FromSeconds(seconds);
            }
            return new RefreshResult(access, refresh, lifetime, RenewalFailure.None, null);
        }

        private static string? FromSetCookie(HttpResponseMessage response)
        {
            if (!response.Headers.TryGetValues("Set-Cookie", out var cookies))
                return null;
            foreach (var cookie in cookies)
            {
                var first = cookie.Split(';')[0];
                if (first.StartsWith(CookieName + "=", StringComparison.Ordinal))
                    return Clean(first);
            }
            return null;
        }

        private static string? Text(JToken? token) =>
            token != null && token.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)token) ? ((string)token!).Trim() : null;

        /// <summary>
        /// Trims what a cookie value can bring along: spaces, quotes, the cookie's name and the cookie attributes
        /// after a semicolon.
        /// </summary>
        internal static string? Clean(string? value)
        {
            if (value == null)
                return null;
            var text = value.Trim();
            var semicolon = text.IndexOf(';');
            if (semicolon >= 0)
                text = text.Substring(0, semicolon).Trim();
            if (text.StartsWith(CookieName + "=", StringComparison.OrdinalIgnoreCase))
                text = text.Substring(CookieName.Length + 1).Trim();
            text = text.Trim('"', '\'').Trim();
            return text.Length == 0 || text.Any(char.IsWhiteSpace) ? null : text;
        }

        private sealed class RefreshResult
        {
            public RefreshResult(string? accessToken, string? refreshToken, TimeSpan? lifetime, RenewalFailure failure, string? error)
            {
                AccessToken = accessToken;
                RefreshToken = refreshToken;
                Lifetime = lifetime;
                Failure = failure;
                Error = error;
            }

            public string? AccessToken { get; }

            public string? RefreshToken { get; }

            public TimeSpan? Lifetime { get; }

            public RenewalFailure Failure { get; }

            public string? Error { get; }

            public static RefreshResult Failed(RenewalFailure failure, string error) => new RefreshResult(null, null, null, failure, error);
        }
    }
}
