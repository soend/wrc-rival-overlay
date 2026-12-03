using System.Text;

namespace WrcRivalOverlay.Core.Tests.Plugin;

/// <summary>
/// Obviously fake refresh tokens shaped like a JWT, built at run time so no token-like text sits in the repo. Only the
/// middle part means anything: a JSON payload with <c>exp</c>.
/// </summary>
internal static class FakeJwt
{
    public static string Expiring(DateTimeOffset exp, string label = "fake") =>
        label + "-header." + Base64Url("{\"exp\":" + exp.ToUnixTimeSeconds() + ",\"note\":\"" + label + "\"}") + "." + label + "-signature";

    private static string Base64Url(string text) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
