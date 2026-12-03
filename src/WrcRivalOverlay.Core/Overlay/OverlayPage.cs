using System;
using System.IO;
using System.Text.RegularExpressions;

namespace WrcRivalOverlay.Core.Overlay
{
    /// <summary>
    /// The overlay page as the plugin and the replay host serve it at <c>/</c>. The source file loads its
    /// typeface from <c>fonts/</c> beside it, so it also works opened from disk. The served copy has the
    /// fonts inlined as data, so the page is one response with nothing else to fetch.
    /// </summary>
    public static class OverlayPage
    {
        private static readonly Lazy<string> Page = new Lazy<string>(Build);

        public static string Html => Page.Value;

        private static string Build()
        {
            var html = ReadText("WrcRivalOverlay.Core.Overlay.overlay.html");
            return Regex.Replace(html, @"url\(""fonts/([a-z0-9-]+\.woff2)""\)", m =>
                "url(\"data:font/woff2;base64," +
                Convert.ToBase64String(ReadBytes("WrcRivalOverlay.Core.Overlay.fonts." + m.Groups[1].Value)) + "\")");
        }

        private static Stream Open(string name) =>
            typeof(OverlayPage).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The core is missing its embedded resource {name}.");

        private static string ReadText(string name)
        {
            using var reader = new StreamReader(Open(name));
            return reader.ReadToEnd();
        }

        private static byte[] ReadBytes(string name)
        {
            using var stream = Open(name);
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
    }
}
