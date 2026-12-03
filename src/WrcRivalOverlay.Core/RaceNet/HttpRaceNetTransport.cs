using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>The real transport: one <see cref="HttpClient"/> GET per request. Network errors surface as exceptions.</summary>
    public sealed class HttpRaceNetTransport : IRaceNetTransport
    {
        public static readonly Uri BaseAddress = new Uri("https://web-api.racenet.com/api/");

        private readonly HttpClient _http;

        public HttpRaceNetTransport(HttpClient http)
        {
            _http = http;
        }

        public async Task<RaceNetResponse> GetAsync(string path, string accessToken, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(BaseAddress, path));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = response.Content == null ? null : await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            return new RaceNetResponse((int)response.StatusCode, body, RetryAfter(response.Headers.RetryAfter));
        }

        private static TimeSpan? RetryAfter(RetryConditionHeaderValue? header)
        {
            if (header?.Delta is TimeSpan delta)
                return delta;
            if (header?.Date is DateTimeOffset date)
                return date - DateTimeOffset.UtcNow;
            return null;
        }
    }
}
