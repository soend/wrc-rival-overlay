namespace WrcRivalOverlay.Host
{
    /// <summary>The browser source texts both hosts show next to the address.</summary>
    public static class BrowserSourceText
    {
        /// <summary>How to set up the browser source in Streamlabs Desktop or OBS, under the address.</summary>
        public const string SetupHint =
            "In Streamlabs Desktop or OBS, add a Browser Source with this address, 1920 wide and 1080 high, and drag it above the game capture. "
            + "If your scene is bigger than 1920 by 1080, right-click the source and choose Transform, then Fit to Screen, so it covers the whole scene. "
            + "The page is transparent and the tower only shows during a stage, so tick Show test tower under Tower to check it. "
            + "If Streamlabs or OBS starts before WRC rival tower, the source shows an error page until WRC rival tower is running. "
            + "It then recovers by itself within about 15 seconds.";
    }
}
