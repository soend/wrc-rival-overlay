namespace WrcRivalOverlay.Host
{
    /// <summary>
    /// The names of the app's two Windows signals. A plugin and an app of different versions must find each other, so
    /// these never change.
    /// </summary>
    public static class AppSignals
    {
        /// <summary>The signal the app holds for as long as it runs. The plugin looks for it.</summary>
        public const string RunningName = @"Local\WrcRivalOverlay.AppRunning";

        /// <summary>The signal a second copy of the app sets, so the first copy comes to the front.</summary>
        public const string WakeName = @"Local\WrcRivalOverlay.AppWake";
    }
}
