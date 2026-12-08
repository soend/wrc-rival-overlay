using System;
using System.Collections.Generic;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>A rectangle on the desktop in WPF's device-independent units.</summary>
    public sealed class WindowBounds : IEquatable<WindowBounds>
    {
        public WindowBounds(double left, double top, double width, double height)
        {
            Left = left;
            Top = top;
            Width = width;
            Height = height;
        }

        public double Left { get; }

        public double Top { get; }

        public double Width { get; }

        public double Height { get; }

        public bool Equals(WindowBounds? other) =>
            other != null && Left == other.Left && Top == other.Top && Width == other.Width && Height == other.Height;

        public override bool Equals(object? obj) => Equals(obj as WindowBounds);

        public override int GetHashCode() => (Left, Top, Width, Height).GetHashCode();

        public override string ToString() => $"{Left},{Top} {Width}x{Height}";
    }

    /// <summary>
    /// Where the window opens: the size and place saved in <c>app.json</c>, as long as enough of its title bar lands on
    /// a screen to drag it by. Otherwise, after a screen was unplugged for instance, it opens in the middle of the first
    /// screen, shrunk to fit if needed.
    /// </summary>
    public static class WindowPlace
    {
        /// <summary>How tall a strip along the top counts as the title bar.</summary>
        private const double TitleBarHeight = 32;

        /// <summary>How much of that strip has to be on one screen.</summary>
        private const double MinimumVisibleWidth = 100;
        private const double MinimumVisibleHeight = 16;

        /// <param name="workAreas">Each screen's area without the taskbar, the first screen first.</param>
        /// <returns>Where to put the window, or null to leave it to Windows: nothing saved, or no screen known.</returns>
        public static WindowBounds? Fit(AppSettings saved, IReadOnlyList<WindowBounds> workAreas, double minWidth = 0, double minHeight = 0)
        {
            if (saved.WindowLeft is not double left || saved.WindowTop is not double top
                || saved.WindowWidth is not double width || saved.WindowHeight is not double height || workAreas.Count == 0
                || !IsNumber(left) || !IsNumber(top) || !IsNumber(width) || !IsNumber(height))
                return null;
            width = Math.Max(width, minWidth);
            height = Math.Max(height, minHeight);
            foreach (var area in workAreas)
            {
                var visibleWidth = Math.Min(left + width, area.Left + area.Width) - Math.Max(left, area.Left);
                var visibleHeight = Math.Min(top + TitleBarHeight, area.Top + area.Height) - Math.Max(top, area.Top);
                if (visibleWidth >= MinimumVisibleWidth && visibleHeight >= MinimumVisibleHeight)
                    return new WindowBounds(left, top, width, height);
            }
            var first = workAreas[0];
            width = Math.Min(width, first.Width);
            height = Math.Min(height, first.Height);
            return new WindowBounds(first.Left + (first.Width - width) / 2, first.Top + (first.Height - height) / 2, width, height);
        }

        private static bool IsNumber(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
