using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.Plugin
{
    /// <summary>
    /// The Preview button's window: the browser source page at half size on a dark background, with the test tower
    /// running while it is open. The test tower goes out on the browser source too, as with Show test tower.
    /// <para>
    /// Lives on SimHub's UI thread. Every WebView2 failure ends as a line in the window and a log line starting
    /// <c>Preview: </c>, never as an exception into SimHub.
    /// </para>
    /// <para>
    /// It opens only while the plugin runs the tower, and shows the host that was in charge when it opened. The plugin
    /// closes it when it stands down, and each take-back makes a new host.
    /// </para>
    /// </summary>
    internal sealed class TowerPreview
    {
        private readonly TowerCharge _charge;
        private readonly string _profileFolder;
        private readonly Action<string> _log;
        private Task<CoreWebView2Environment>? _environment;
        private PreviewWindow? _window;

        // The host the open window shows. Null while no window is open.
        private OverlayHost? _host;

        // Whether this window turned the test tower on, so closing it turns off only what it started.
        private bool _startedTestTower;

        public TowerPreview(TowerCharge charge, string profileFolder, Action<string> log)
        {
            _charge = charge;
            _profileFolder = profileFolder;
            _log = log;
        }

        /// <summary>
        /// Opens the window, or brings it to the front if it is open already. Does nothing while the plugin does not
        /// run the tower.
        /// </summary>
        public async void Open()
        {
            if (_window != null)
            {
                _window.Activate();
                return;
            }
            var host = _charge.InCharge ? _charge.CurrentHost : null;
            if (host == null)
                return;
            var window = new PreviewWindow();
            _window = window;
            _host = host;
            window.Closed += (s, e) => OnClosed(window, host);
            window.Show();
            if (!host.ShowTestTower)
            {
                host.ShowTestTower = true;
                _startedTestTower = true;
            }
            try
            {
                var environment = await EnvironmentAsync();
                if (window.IsClosed)
                    return;
                await window.View.EnsureCoreWebView2Async(environment);
                if (window.IsClosed)
                    return;
                var core = window.View.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                // The window shows the plugin's own page and nothing else.
                core.NavigationStarting += (s, e) =>
                {
                    if (!IsOverlayPage(host, e.Uri))
                        e.Cancel = true;
                };
                core.NewWindowRequested += (s, e) => e.Handled = true;
                core.ProcessFailed += (s, e) => _log("Preview: browser process failed: " + e.ProcessFailedKind + ".");
                host.SettingsChanged += OnSettings;
                window.Address = host.BrowserSourceAddress;
                core.Navigate(window.Address);
            }
            catch (Exception e)
            {
                _log("Preview: could not start the browser: " + e.GetType().Name + ": " + e.Message);
                if (!window.IsClosed)
                    window.Say("The preview could not start: " + e.Message);
            }
        }

        /// <summary>Closes the window when the plugin stops or stands down.</summary>
        public void Close() => _window?.Close();

        private void OnClosed(PreviewWindow window, OverlayHost host)
        {
            host.SettingsChanged -= OnSettings;
            if (_window == window)
            {
                _window = null;
                _host = null;
            }
            if (_startedTestTower)
            {
                _startedTestTower = false;
                host.ShowTestTower = false;
            }
        }

        /// <summary>Follows a port change. Comes from any thread.</summary>
        private void OnSettings(PluginSettings settings) => Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            var window = _window;
            var host = _host;
            if (window == null || host == null || window.IsClosed || window.Address == null)
                return;
            var address = host.BrowserSourceAddress;
            if (window.Address == address)
                return;
            window.Address = address;
            window.View.CoreWebView2?.Navigate(address);
        }));

        private static bool IsOverlayPage(OverlayHost host, string uri) =>
            uri.StartsWith(host.BrowserSourceAddress, StringComparison.OrdinalIgnoreCase);

        private Task<CoreWebView2Environment> EnvironmentAsync()
        {
            var environment = _environment;
            if (environment == null || environment.IsFaulted || environment.IsCanceled)
                environment = _environment = CreateEnvironmentAsync();
            return environment;
        }

        private async Task<CoreWebView2Environment> CreateEnvironmentAsync()
        {
            Directory.CreateDirectory(_profileFolder);
            return await CoreWebView2Environment.CreateAsync(null, _profileFolder);
        }

        private sealed class PreviewWindow : Window
        {
            private readonly TextBlock _line;

            public PreviewWindow()
            {
                Title = "Rival tower preview";
                SizeToContent = SizeToContent.WidthAndHeight;
                ResizeMode = ResizeMode.CanMinimize;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                ShowInTaskbar = true;
                Background = WindowColors.Background;
                _line = new TextBlock
                {
                    Text = "The test tower at half size. While this window is open, it also shows on the browser source.",
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = WindowColors.Text,
                    Margin = new Thickness(12, 8, 12, 8),
                };
                // The page scales its 1920 by 1080 canvas to fit, so 960 by 540 shows it at half size.
                View = new WebView2
                {
                    Width = 960,
                    Height = 540,
                    DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x2a, 0x2e, 0x35),
                };
                var panel = new DockPanel { Width = 960 };
                DockPanel.SetDock(_line, Dock.Top);
                panel.Children.Add(_line);
                panel.Children.Add(View);
                Content = panel;
            }

            public WebView2 View { get; }

            public bool IsClosed { get; private set; }

            /// <summary>The page showing. A new port moves it.</summary>
            public string? Address { get; set; }

            public void Say(string line) => _line.Text = line;

            protected override void OnClosed(EventArgs e)
            {
                IsClosed = true;
                View.Dispose();
                base.OnClosed(e);
            }
        }
    }
}
