using System;
using System.Globalization;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>
    /// The scale the Appearance tab's picture draws the tower at, against its size on a 1920 by 1080 stream. The
    /// picture's page reports it as <c>scale:</c> and a number, and the line under the picture says it in words.
    /// </summary>
    public static class PictureScale
    {
        private const string Prefix = "scale:";

        /// <summary>From this scale up the picture counts as actual size. Below it a pixel or more is missing.</summary>
        private const double Actual = 0.995;

        /// <summary>
        /// Reads a scale the page reported. Only a number above 0 and up to 1 counts: the picture never draws larger
        /// than actual size.
        /// </summary>
        public static bool TryRead(string? message, out double scale)
        {
            scale = 0;
            if (message == null || !message.StartsWith(Prefix, StringComparison.Ordinal))
                return false;
            // Remove, not Substring: the tests build this file for .NET 10, whose analyzers ask for a span there, and
            // .NET Framework has no TryParse that takes one.
            var number = message.Remove(0, Prefix.Length);
            if (!double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var read)
                || double.IsNaN(read) || read <= 0 || read > 1.0005)
                return false;
            scale = Math.Min(1, read);
            return true;
        }

        /// <summary>The line under the picture.</summary>
        public static string Line(double scale)
        {
            if (scale >= Actual)
                return "Actual size. One pixel here is one pixel of a 1920 by 1080 stream.";
            var percent = Math.Max(1, (int)Math.Round(scale * 100));
            // 99.4% would round to 100, which the line above already claims.
            percent = Math.Min(99, percent);
            return "Shown at " + percent.ToString(CultureInfo.InvariantCulture)
                + "% of its size on stream. Make the window bigger to see it at actual size.";
        }
    }
}
