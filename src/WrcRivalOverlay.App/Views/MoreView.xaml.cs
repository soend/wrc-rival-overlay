using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Windows;

namespace WrcRivalOverlay.App.Views
{
    /// <summary>
    /// The More tab: the Time Trial tower's switch, the web server's port, the two saves for making test data with
    /// their folders, the log folder, and About with the plugin's links and the version. Log lines start with
    /// <c>More tab: </c>.
    /// </summary>
    internal sealed partial class MoreView : UserControl, IAppView
    {
        private AppViewContext? _context;

        public MoreView()
        {
            InitializeComponent();
            // Unlike the appearance boxes, the port applies only on Enter or when the box loses the keyboard: each new
            // port is tried at once, and typing 9000 would try 9, 90 and 900 on the way.
            Port.LostKeyboardFocus += (s, e) => CommitPort();
            Port.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                    CommitPort();
            };
        }

        public void Attach(AppViewContext context)
        {
            _context = context;
            Version.Text = BuildVersion.Line(typeof(MoreView).Assembly);
        }

        public void Close()
        {
            // Nothing runs on its own here.
        }

        public void Show(AppStatus status)
        {
            var port = status.Settings.Port.ToString(CultureInfo.InvariantCulture);
            if (Port.Text != port && !Port.IsKeyboardFocusWithin)
                Port.Text = port;
            TimeTrialOn.IsChecked = status.Settings.TimeTrialOn;
            SaveRaceNetData.IsChecked = status.Settings.SaveRaceNetData;
            SaveTelemetry.IsChecked = status.AppSettings.SaveTelemetry;
        }

        /// <summary>A port that reads goes to the runner, which keeps it in range. Then the box shows the port in use.</summary>
        private void CommitPort()
        {
            var context = _context;
            if (context == null)
                return;
            if (int.TryParse(Port.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)
                && port != context.Runner.Status.Settings.Port)
                context.Runner.ChangeSettings(s => s.Port = port);
            Port.Text = context.Runner.Status.Settings.Port.ToString(CultureInfo.InvariantCulture);
        }

        // While the app does not serve the tower the runner changes nothing and says nothing, so the toggle shows the
        // saved value again at once rather than stay as clicked.
        private void SaveRaceNetData_Click(object sender, RoutedEventArgs e)
        {
            var context = _context;
            if (context == null)
                return;
            context.Runner.ChangeSettings(s => s.SaveRaceNetData = SaveRaceNetData.IsChecked == true);
            Show(context.Runner.Status);
        }

        private void TimeTrialOn_Click(object sender, RoutedEventArgs e)
        {
            var context = _context;
            if (context == null)
                return;
            context.Runner.ChangeSettings(s => s.TimeTrialOn = TimeTrialOn.IsChecked == true);
            Show(context.Runner.Status);
        }

        private void SaveTelemetry_Click(object sender, RoutedEventArgs e) =>
            _context?.Runner.ChangeAppSettings(s => s.SaveTelemetry = SaveTelemetry.IsChecked == true);

        private void OpenRaceNetFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(_context?.Runner.Paths.RaceNetSavesFolder);

        private void OpenTelemetryFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(_context?.Runner.Paths.TelemetrySavesFolder);

        private void OpenLogFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(_context?.Runner.Paths.LogsFolder);

        /// <summary>Opens a folder in Explorer, made first if nothing has been saved in it yet.</summary>
        private void OpenFolder(string? folder)
        {
            if (folder == null)
                return;
            try
            {
                Directory.CreateDirectory(folder);
                using (Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true }))
                {
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException
                || ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
            {
                _context?.Log("More tab: could not open " + folder + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>Opens an About link in the Driver's own browser. The link's tooltip shows the address.</summary>
        private void Link_Click(object sender, RoutedEventArgs e)
        {
            if (_context != null && sender is Hyperlink link && link.Tag is string address
                && Uri.TryCreate(address, UriKind.Absolute, out var page))
                WindowsNotification.OpenPage(page, _context.Log);
        }
    }
}
