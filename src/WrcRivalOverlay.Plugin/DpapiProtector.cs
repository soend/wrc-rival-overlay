using System.Security.Cryptography;
using System.Text;
using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Plugin
{
    /// <summary>
    /// Windows data protection for the current Windows user, so only that user on this PC can read the stored token.
    /// </summary>
    internal sealed class DpapiProtector : ITokenProtector
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("WrcRivalOverlay sign-in 1");

        public byte[] Protect(byte[] plain) => ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);

        public byte[] Unprotect(byte[] protectedData) => ProtectedData.Unprotect(protectedData, Entropy, DataProtectionScope.CurrentUser);
    }
}
