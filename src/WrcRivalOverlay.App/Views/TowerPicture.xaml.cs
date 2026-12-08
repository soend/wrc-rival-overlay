using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace WrcRivalOverlay.App.Views
{
    /// <summary>
    /// A live picture of the tower: the served page in a WebView2, scaled to fit a 16 by 9 frame, with "Nothing
    /// showing" in its place while the page shows nothing. The page itself says when it shows something, through a
    /// small script that watches its tower and notice for the <c>hidden</c> attribute.
    /// <para>
    /// When WebView2 cannot start, because its runtime is missing or its profile folder cannot be made, the frame says
    /// so in plain text and the rest of the window carries on. Log lines start with <c>Picture: </c>. UI thread only.
    /// </para>
    /// </summary>
    internal sealed partial class TowerPicture : UserControl
    {
        // Runs in the page before its own script. Tells the app "shown" or "hidden" each time that changes. A page
        // without the tower's elements counts as shown, so a changed page never hides the picture for good.
        private const string WatchScript = @"(function () {
  var last = null;
  function report() {
    var tower = document.getElementById('tower');
    var notice = document.getElementById('notice');
    var shown = (!tower && !notice) || (tower && !tower.hidden) || (notice && !notice.hidden);
    shown = !!shown;
    if (shown === last) return;
    last = shown;
    window.chrome.webview.postMessage(shown ? 'shown' : 'hidden');
  }
  document.addEventListener('DOMContentLoaded', function () {
    report();
    new MutationObserver(report).observe(document.documentElement, { attributes: true, subtree: true, attributeFilter: ['hidden'] });
  });
})();";

        private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(3);

        private readonly DispatcherTimer _retry;
        private PreviewBrowser? _browser;
        private Action<string> _log = _ => { };
        private CoreWebView2? _core;
        private string? _address;
        private bool _started;
        private bool _failed;

        public TowerPicture()
        {
            InitializeComponent();
            // What shows through the transparent page. The same grey as the frame.
            View.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x2a, 0x2e, 0x35);
            _retry = new DispatcherTimer { Interval = RetryAfter };
            _retry.Tick += (s, e) =>
            {
                _retry.Stop();
                Navigate();
            };
            SizeChanged += (s, e) =>
            {
                if (e.WidthChanged)
                    Frame.Height = Math.Round(e.NewSize.Width * 9 / 16);
            };
            Loaded += (s, e) => StartOnce();
        }

        /// <summary>Gives the picture its browser. It starts once the control is in a shown window.</summary>
        public void Use(PreviewBrowser browser, Action<string> log)
        {
            _browser = browser;
            _log = log;
            if (IsLoaded)
                StartOnce();
        }

        /// <summary>The page to show. A new address loads at once; the same one again does nothing.</summary>
        public void ShowAddress(string? address)
        {
            if (address == _address)
                return;
            _address = address;
            ShowTower(false);
            Navigate();
        }

        private void StartOnce()
        {
            if (_started || _browser == null)
                return;
            _started = true;
            _ = StartAsync(_browser);
        }

        private async Task StartAsync(PreviewBrowser browser)
        {
            try
            {
                var environment = await browser.EnvironmentAsync();
                await View.EnsureCoreWebView2Async(environment);
                var core = View.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreBrowserAcceleratorKeysEnabled = false;
                core.Settings.IsBuiltInErrorPageEnabled = false;
                // The picture shows the tower's own page and nothing else.
                core.NavigationStarting += (s, e) =>
                {
                    if (_address == null || !e.Uri.StartsWith(_address, StringComparison.OrdinalIgnoreCase))
                        e.Cancel = true;
                };
                core.NewWindowRequested += (s, e) => e.Handled = true;
                core.NavigationCompleted += (s, e) =>
                {
                    if (e.IsSuccess)
                        return;
                    // The tower's web server is not up yet, or another program holds its port. Try again shortly.
                    ShowTower(false);
                    _retry.Stop();
                    _retry.Start();
                };
                core.WebMessageReceived += OnMessage;
                core.ProcessFailed += OnProcessFailed;
                await core.AddScriptToExecuteOnDocumentCreatedAsync(WatchScript);
                _core = core;
                Navigate();
            }
            catch (Exception e)
            {
                _log("Picture: the browser could not start: " + e);
                Fail(PreviewBrowser.Reason(e));
            }
        }

        private void Navigate()
        {
            if (_core == null || _address == null || _failed)
                return;
            try
            {
                _core.Navigate(_address);
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.Runtime.InteropServices.COMException)
            {
                _log("Picture: could not load " + _address + ": " + e.GetType().Name + ": " + e.Message);
            }
        }

        private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string message;
            try
            {
                message = e.TryGetWebMessageAsString();
            }
            catch (ArgumentException)
            {
                return;
            }
            if (_address == null || e.Source == null || !e.Source.StartsWith(_address, StringComparison.OrdinalIgnoreCase))
                return;
            ShowTower(message == "shown");
        }

        private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
        {
            _log("Picture: browser process failed: " + e.ProcessFailedKind + ".");
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            {
                Fail("The live picture stopped because its browser closed. It comes back when the app starts again.");
                return;
            }
            ShowTower(false);
            _retry.Stop();
            _retry.Start();
        }

        /// <summary>Shows the browser while the page shows the tower, and the placeholder while it does not.</summary>
        private void ShowTower(bool shown)
        {
            if (_failed)
                return;
            View.Visibility = shown ? Visibility.Visible : Visibility.Hidden;
            Placeholder.Visibility = shown ? Visibility.Hidden : Visibility.Visible;
        }

        private void Fail(string text)
        {
            _failed = true;
            _retry.Stop();
            View.Visibility = Visibility.Collapsed;
            Placeholder.Text = text;
            Placeholder.Visibility = Visibility.Visible;
        }
    }
}
