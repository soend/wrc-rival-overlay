using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Threading;
using WpfApplication = System.Windows.Application;

namespace WrcRivalOverlay.Windows
{
    /// <summary>
    /// Raises a Windows notification through a tray icon's balloon, which Windows 10 and 11 show as a toast. The icon
    /// goes away after a minute. Clicking the notification brings SimHub to the front, or does what the caller asked.
    /// The app always says what a click does. An app that exits sooner calls <see cref="DisposeAll"/>, or the icon stays
    /// in the notification area until the mouse passes over it.
    /// <para>Log lines start with <c>Notification: </c>.</para>
    /// </summary>
    internal static class WindowsNotification
    {
        private static readonly TimeSpan IconLifetime = TimeSpan.FromMinutes(1);

        // The icons still showing. Touched on the UI thread only.
        private static readonly List<NotifyIcon> Live = new List<NotifyIcon>();

        /// <param name="clicked">Runs when the notification is clicked, instead of bringing SimHub forward.</param>
        /// <param name="info">An information icon instead of a warning one.</param>
        public static void Show(string title, string text, Action<string> log, Action? clicked = null, bool info = false)
        {
            var dispatcher = WpfApplication.Current?.Dispatcher;
            if (dispatcher == null)
            {
                log("Notification: not shown, there is no WPF dispatcher.");
                return;
            }
            dispatcher.BeginInvoke(new Action(() =>
            {
                NotifyIcon? icon = null;
                try
                {
                    icon = new NotifyIcon { Icon = info ? SystemIcons.Information : SystemIcons.Warning, Text = "WRC rival tower", Visible = true };
                    var shown = icon;
                    shown.BalloonTipClicked += (s, e) => (clicked ?? (() => BringSimHubForward(log)))();
                    // A balloon is limited to 63 characters of title and 255 of text.
                    shown.ShowBalloonTip((int)IconLifetime.TotalMilliseconds, Clip(title, 63), Clip(text, 255),
                        info ? ToolTipIcon.Info : ToolTipIcon.Warning);
                    var timer = new DispatcherTimer { Interval = IconLifetime };
                    timer.Tick += (s, e) =>
                    {
                        timer.Stop();
                        Live.Remove(shown);
                        shown.Dispose();
                    };
                    timer.Start();
                    Live.Add(shown);
                    log("Notification: shown: " + title);
                }
                catch (Exception e)
                {
                    icon?.Dispose();
                    log("Notification: failed: " + e.GetType().Name + ": " + e.Message);
                }
            }));
        }

        /// <summary>Takes away every notification icon still showing. Call it on the UI thread as the app exits.</summary>
        public static void DisposeAll()
        {
            foreach (var icon in Live)
                icon.Dispose();
            Live.Clear();
        }

        private static void BringSimHubForward(Action<string> log)
        {
            try
            {
                var window = WpfApplication.Current?.MainWindow;
                if (window == null)
                    return;
                if (window.WindowState == System.Windows.WindowState.Minimized)
                    window.WindowState = System.Windows.WindowState.Normal;
                window.Show();
                window.Activate();
            }
            catch (Exception e)
            {
                log("Notification: could not bring SimHub forward: " + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>Opens a web page in the default browser.</summary>
        public static void OpenPage(Uri page, Action<string> log)
        {
            try
            {
                using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true }))
                {
                }
            }
            catch (Exception e)
            {
                log("Notification: could not open " + page + ": " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static string Clip(string text, int length) => text.Length <= length ? text : text.Substring(0, length - 1) + "…";
    }
}
