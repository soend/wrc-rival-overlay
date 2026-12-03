using System.Threading;
using System.Threading.Tasks;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>
    /// Hands the client a RaceNet access token. The plugin owns sign-in and token storage; the core only asks.
    /// Both methods return null when there is no way to get a token, which the client reports as a sign-in failure.
    /// </summary>
    public interface IAccessTokenProvider
    {
        /// <summary>The current access token, renewing it first if the provider knows it has expired.</summary>
        Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken);

        /// <summary>Called when RaceNet rejects the current token. Returns a fresh one.</summary>
        Task<string?> RenewAccessTokenAsync(CancellationToken cancellationToken);
    }
}
