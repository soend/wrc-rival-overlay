using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// The app's icon as pictures for WPF: the title bar's and the tray's. The exe's own icon is
    /// <c>Assets\WrcRivalOverlay.ico</c>, which the build puts into the exe and the taskbar uses.
    /// </summary>
    internal static class AppIcon
    {
        private static readonly int[] Sizes = { 16, 20, 24, 32, 48 };

        /// <summary>The picture closest to, and not smaller than, <paramref name="pixels"/> square. Null if it cannot load.</summary>
        public static BitmapSource? Load(double pixels, Action<string> log)
        {
            var size = Sizes[Sizes.Length - 1];
            foreach (var candidate in Sizes)
            {
                if (candidate >= pixels)
                {
                    size = candidate;
                    break;
                }
            }
            try
            {
                var decoded = BitmapFrame.Create(new Uri($"pack://application:,,,/Assets/icon-{size}.png", UriKind.Absolute),
                    BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                // The tray copies the pixels as premultiplied 32-bit colour, so give it exactly that.
                var converted = new FormatConvertedBitmap(decoded, PixelFormats.Pbgra32, null, 0);
                converted.Freeze();
                return converted;
            }
            catch (Exception e)
            {
                log("Window: could not load the " + size + " pixel icon: " + e.GetType().Name + ": " + e.Message);
                return null;
            }
        }

        /// <summary>How many screen pixels one WPF unit is on the main screen, 1 at 100 % scaling.</summary>
        public static double Scale(Visual? visual)
        {
            if (visual != null)
            {
                var source = PresentationSource.FromVisual(visual);
                if (source?.CompositionTarget != null)
                    return source.CompositionTarget.TransformToDevice.M11;
            }
            return 1;
        }
    }
}
