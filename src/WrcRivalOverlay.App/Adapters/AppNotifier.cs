using System;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Windows;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// The app's Windows notifications, through the plugin's tray balloon. A click opens the notification's page, or
    /// brings the window back from the tray. The sign-in notification has the warning icon, the others the information
    /// icon. Returns at once from any thread: the balloon is made on the UI thread.
    /// </summary>
    internal sealed class AppNotifier : IAppNotifier
    {
        private readonly Action<string> _log;

        public AppNotifier(Action<string> log)
        {
            _log = log;
        }

        /// <summary>What a click on a notification without a page does. Set once the window exists. Runs on the UI thread.</summary>
        public Action? BringBack { get; set; }

        public void Show(string title, string text, Uri? page) =>
            WindowsNotification.Show(title, text, _log,
                page != null ? () => WindowsNotification.OpenPage(page, _log) : () => BringBack?.Invoke(),
                info: title != SignInSession.NotificationTitle);
    }
}
