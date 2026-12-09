using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// Keeps the app in Windows' light or dark mode, at start and whenever it changes, unless the switch in the title
    /// bar chose a mode of its own, and sets the few colours the app draws itself in the mode's shade. UI thread only.
    /// <para>
    /// WPF UI 4.3.0 decides the mode from the name of the Windows theme file first, and reads the "apps use light
    /// theme" switch only when the name says nothing. A PC on the plain Windows theme with dark mode switched on can
    /// still name aero.theme, and would get a light window. Windows' own apps follow the switch, so the app does too:
    /// once WPF UI has applied its choice, a different answer from the switch wins. High contrast is left to WPF UI.
    /// </para>
    /// </summary>
    internal static class WindowTheme
    {
        private const string PersonalizeKey = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        /// <summary>
        /// Colours WPF UI has no brush for, each with its light and its dark shade. The dark ones are the mock-up's.
        /// The views use them through DynamicResource, so they change with the mode.
        /// </summary>
        private static readonly IReadOnlyList<(string Key, Color Light, Color Dark)> Palette = new[]
        {
            // The small line under a setting. The mock-up's dimmest text in dark. In light it is darker than WPF UI's
            // secondary text, which came out washed out at this size: WPF draws small text thin on a Mica window.
            ("HelpTextBrush", Color.FromArgb(0xB8, 0, 0, 0), Color.FromRgb(0x9A, 0x9A, 0x9A)),
            // Names that are dimmer than the normal text: a tab that is not chosen, a group's title, the title bar,
            // the number beside a slider. WPF UI's secondary text in dark, and darker than it in light for the same
            // reason.
            ("SecondaryTextBrush", Color.FromArgb(0xB8, 0, 0, 0), Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF)),
            // Behind the status row while nothing is wrong and nothing is live.
            ("StatusInfoBackgroundBrush", Color.FromRgb(0xE6, 0xEE, 0xF6), Color.FromRgb(0x2B, 0x2F, 0x36)),
            // A ready check line that waits, and the white glyph on it in both modes.
            ("WaitingMarkBrush", Color.FromRgb(0x75, 0x75, 0x75), Color.FromRgb(0x77, 0x77, 0x77)),
            ("WaitingMarkGlyphBrush", Colors.White, Colors.White),
        };

        // What app.json holds for the switch in the title bar: ThemeChoice.Light, ThemeChoice.Dark, or null to follow
        // Windows.
        private static string? s_saved;

        /// <summary>Raised after the window's mode was set or checked, so the switch can show the right picture.</summary>
        public static event Action? Settled;

        /// <summary>Whether the window is dark right now.</summary>
        public static bool IsDark => ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;

        /// <summary>
        /// Follows Windows' mode from now on, or keeps to <paramref name="saved"/> when the switch chose a mode. Call
        /// once, for the main window, after it is built.
        /// </summary>
        public static void Follow(Window window, string? saved)
        {
            s_saved = saved;
            SystemThemeWatcher.Watch(window);
            // WPF UI raises Changed while it swaps its dictionaries, so the check waits until it is done.
            ApplicationThemeManager.Changed += (theme, accent) => window.Dispatcher.BeginInvoke(new Action(Settle));
            Settle();
        }

        /// <summary>
        /// A click on the switch: the window changes to the other mode. Returns what to save in <c>app.json</c>, which
        /// is null when the click went back to Windows' own mode.
        /// </summary>
        public static string? Switch()
        {
            // When Windows' switch cannot be read, the mode WPF UI chose stands in for it.
            var windowsDark = (AppsMode() ?? ApplicationThemeManager.GetSystemTheme() switch
            {
                SystemTheme.Dark or SystemTheme.CapturedMotion or SystemTheme.Glow => ApplicationTheme.Dark,
                _ => ApplicationTheme.Light,
            }) == ApplicationTheme.Dark;
            s_saved = ThemeChoice.AfterSwitch(IsDark ? ThemeChoice.Dark : ThemeChoice.Light, windowsDark);
            Settle();
            return s_saved;
        }

        private static void Settle()
        {
            var theme = ApplicationThemeManager.GetAppTheme();
            var wanted = s_saved == ThemeChoice.Dark ? ApplicationTheme.Dark
                : s_saved == ThemeChoice.Light ? ApplicationTheme.Light
                : AppsMode();
            if (wanted != null && theme != wanted && theme != ApplicationTheme.HighContrast && !SystemParameters.HighContrast)
            {
                // Raises Changed again, and the next Settle finds nothing to correct.
                ApplicationThemeManager.Apply(wanted.Value);
                theme = wanted.Value;
            }
            var dark = theme == ApplicationTheme.Dark;
            // A queued call can land after the app has gone.
            var resources = Application.Current?.Resources;
            if (resources == null) return;
            foreach (var (key, light, darkColor) in Palette)
            {
                var brush = new SolidColorBrush(dark ? darkColor : light);
                brush.Freeze();
                resources[key] = brush;
            }
            Settled?.Invoke();
        }

        /// <summary>Windows' "apps use light theme" switch, or null when it is missing or cannot be read.</summary>
        private static ApplicationTheme? AppsMode()
        {
            try
            {
                return Registry.GetValue(PersonalizeKey, "AppsUseLightTheme", null) switch
                {
                    int value when value == 0 => ApplicationTheme.Dark,
                    int _ => ApplicationTheme.Light,
                    _ => null,
                };
            }
            catch (Exception e) when (e is SecurityException || e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
