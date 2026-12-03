using System;
using System.Threading;
using System.Threading.Tasks;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>
    /// Sends one GET request to RaceNet. The path is relative to <c>https://web-api.racenet.com/api/</c>.
    /// A transport may throw on a network failure; the client treats that as a failed request.
    /// </summary>
    public interface IRaceNetTransport
    {
        Task<RaceNetResponse> GetAsync(string path, string accessToken, CancellationToken cancellationToken);
    }

    /// <summary>What came back from one request.</summary>
    public sealed class RaceNetResponse
    {
        public RaceNetResponse(int statusCode, string? body, TimeSpan? retryAfter = null)
        {
            StatusCode = statusCode;
            Body = body;
            RetryAfter = retryAfter;
        }

        public int StatusCode { get; }

        public string? Body { get; }

        /// <summary>The wait RaceNet asked for in a <c>Retry-After</c> header, if any.</summary>
        public TimeSpan? RetryAfter { get; }
    }
}
