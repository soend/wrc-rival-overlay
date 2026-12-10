namespace WrcRivalOverlay.Host
{
    /// <summary>The browser source texts both hosts show next to the address.</summary>
    public static class BrowserSourceText
    {
        private const string Start =
            "In Streamlabs Desktop or OBS, add a Browser Source with this address, 1920 wide and 1080 high, and drag it above the game capture. "
            + "If your scene is bigger than 1920 by 1080, right-click the source and choose Transform, then Fit to Screen, so it covers the whole scene. "
            + "The page is transparent and the tower only shows during a stage, so ";

        private const string End =
            " to check it. "
            + "If Streamlabs or OBS starts before WRC rival tower, the source shows an error page until WRC rival tower is running. "
            + "It then recovers by itself within about 15 seconds.";

        /// <summary>
        /// How to set up the browser source in Streamlabs Desktop or OBS, under the address on the plugin's screen.
        /// Show test tower is in that screen's Tower section.
        /// </summary>
        public const string SetupHint = Start + "tick Show test tower under Tower" + End;

        /// <summary>The same for the app, whose Show test tower sits on the Dashboard, right above this hint.</summary>
        public const string AppSetupHint = Start + "turn on Show test tower" + End;
    }
}
