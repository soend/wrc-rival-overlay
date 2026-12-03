using System.Windows;
using System.Windows.Media;

namespace WrcRivalOverlay.Plugin
{
    /// <summary>The 24 by 24 left-menu icon: four rows of a timing tower, the third one marked as the Driver's.</summary>
    internal static class PluginIcon
    {
        public static readonly ImageSource Image = Build();

        private static ImageSource Build()
        {
            var rows = new GeometryGroup();
            foreach (var top in new[] { 3.0, 8.0, 18.0 })
                rows.Children.Add(new RectangleGeometry(new Rect(3, top, 18, 3.5)));
            var driver = new RectangleGeometry(new Rect(1, 12.5, 22, 4));
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 24, 24))));
            drawing.Children.Add(new GeometryDrawing(Brushes.White, null, rows));
            drawing.Children.Add(new GeometryDrawing(Brushes.White, null, driver));
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }
}
