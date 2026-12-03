using System.Windows.Media;

namespace WrcRivalOverlay.Plugin
{
    /// <summary>
    /// Colours for the plugin's own windows. SimHub's theme gives a window a dark background but leaves text black, so
    /// the windows set both themselves.
    /// </summary>
    internal static class WindowColors
    {
        public static readonly Brush Background = Frozen(Color.FromRgb(0x1f, 0x22, 0x28));

        public static readonly Brush Text = Frozen(Color.FromRgb(0xe6, 0xe8, 0xec));

        private static Brush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
