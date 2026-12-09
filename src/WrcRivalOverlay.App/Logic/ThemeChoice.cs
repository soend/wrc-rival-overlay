namespace WrcRivalOverlay.App.Logic
{
    /// <summary>
    /// Whether the window is light or dark. It follows Windows until the switch in the title bar says otherwise, and
    /// <c>app.json</c> keeps what the switch said as <see cref="AppSettings.Theme"/>.
    /// </summary>
    public static class ThemeChoice
    {
        /// <summary>The saved choice for a light window whatever Windows says.</summary>
        public const string Light = "light";

        /// <summary>The saved choice for a dark window whatever Windows says.</summary>
        public const string Dark = "dark";

        /// <summary>
        /// Whether the window is dark. Anything saved other than <see cref="Light"/> and <see cref="Dark"/>, null
        /// included, follows Windows.
        /// </summary>
        public static bool IsDark(string? saved, bool windowsDark) =>
            saved == Dark || (saved != Light && windowsDark);

        /// <summary>
        /// What to save after a click on the switch, which always changes the window to the other look. The other look
        /// is saved only while it differs from Windows' own. A click back to what Windows has saves null, and the
        /// window follows Windows again.
        /// </summary>
        public static string? AfterSwitch(string? saved, bool windowsDark)
        {
            var dark = !IsDark(saved, windowsDark);
            if (dark == windowsDark)
                return null;
            return dark ? Dark : Light;
        }
    }
}
