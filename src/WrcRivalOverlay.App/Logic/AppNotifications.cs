using System;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>Raises a Windows notification. The Windows side is a tray balloon, as in the plugin.</summary>
    public interface IAppNotifier
    {
        /// <summary>Shows a notification. Must return at once, from any thread.</summary>
        /// <param name="page">What a click opens in the browser, or null to bring the app's window back.</param>
        void Show(string title, string text, Uri? page);
    }

    /// <summary>
    /// When the app raises a Windows notification: once ever on the first minimise, "Sign in again" only while the app
    /// sits in the tray, and a new release once, which <see cref="UpdateChecker"/> keeps track of through the shared
    /// <c>update-notified.txt</c>. Safe to call from any thread.
    /// </summary>
    public sealed class AppNotifications
    {
        public const string TrayNoticeTitle = "WRC rival tower is still running";

        public const string TrayNoticeText = "It keeps serving the tower from the tray. Click the icon to open it.";

        private readonly IAppNotifier _notifier;
        private readonly Func<bool> _trayNoticeShown;
        private readonly Action _markTrayNoticeShown;
        private readonly Action<string> _log;
        private readonly object _lock = new object();
        private bool _inTray;
        private (string Title, string Text)? _heldSignIn;

        /// <param name="trayNoticeShown">Whether <c>app.json</c> says the first-minimise notice was shown.</param>
        /// <param name="markTrayNoticeShown">Stores in <c>app.json</c> that it was.</param>
        public AppNotifications(IAppNotifier notifier, Func<bool> trayNoticeShown, Action markTrayNoticeShown, Action<string> log)
        {
            _notifier = notifier;
            _trayNoticeShown = trayNoticeShown;
            _markTrayNoticeShown = markTrayNoticeShown;
            _log = log;
        }

        /// <summary>The window went to the tray. Shows the first-minimise notice once, then a held "Sign in again".</summary>
        public void EnteredTray()
        {
            bool trayNotice;
            (string Title, string Text)? signIn;
            lock (_lock)
            {
                _inTray = true;
                trayNotice = !_trayNoticeShown();
                if (trayNotice)
                    _markTrayNoticeShown();
                signIn = _heldSignIn;
                _heldSignIn = null;
            }
            if (trayNotice)
                Show(TrayNoticeTitle, TrayNoticeText, null);
            if (signIn != null)
                Show(signIn.Value.Title, signIn.Value.Text, null);
        }

        /// <summary>The window is back from the tray.</summary>
        public void LeftTray()
        {
            lock (_lock)
                _inTray = false;
        }

        /// <summary>
        /// The sign-in session asks the Driver to sign in again. Shown now while in the tray. With the window open the
        /// status row says it, and the notification waits for the tray.
        /// </summary>
        public void SignInNeeded(string title, string text)
        {
            lock (_lock)
            {
                if (!_inTray)
                {
                    _heldSignIn = (title, text);
                    return;
                }
            }
            Show(title, text, null);
        }

        /// <summary>The sign-in no longer needs the Driver, so a held notification is dropped.</summary>
        public void SignInSettled()
        {
            lock (_lock)
                _heldSignIn = null;
        }

        /// <summary>The update check found a release it has not notified before.</summary>
        public void UpdateFound(PluginRelease release) => Show(UpdateChecker.NoticeTitle(release), UpdateChecker.NoticeText, release.Page);

        private void Show(string title, string text, Uri? page)
        {
            try
            {
                _notifier.Show(title, text, page);
            }
            catch (Exception e)
            {
                _log("Notification: failed: " + e.GetType().Name + ": " + e.Message);
            }
        }
    }
}
