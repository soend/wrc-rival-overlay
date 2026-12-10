using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.App.Views
{
    /// <summary>
    /// A live picture of the tower: the served page in a WebView2, with "Nothing showing" in its place while the page
    /// shows nothing. The whole 1920 by 1080 page in a frame this size would draw the tower too small to read, so the
    /// picture shows the tower's corner of it. On the Dashboard that is a close-up in a 4 by 3 frame, with the tower
    /// as large as the frame allows. On Appearance, with <see cref="ShowsSettings"/>, the frame takes all the room it
    /// is given and draws the tower at the size it has on stream. The page itself says when it shows something,
    /// through a small script that watches its tower and notice for the <c>hidden</c> attribute.
    /// <para>
    /// When WebView2 cannot start, because its runtime is missing or its profile folder cannot be made, the frame says
    /// so in plain text and the rest of the window carries on. Log lines start with <c>Picture: </c>. UI thread only.
    /// </para>
    /// <para>
    /// The browser starts the first time the picture itself is visible, with the browser shown: WebView2 started inside
    /// a hidden or collapsed parent can stall or draw its first page unscaled. So a picture on a tab not yet opened,
    /// or in a window that starts in the tray, starts once it shows. The browser hides only after the page says
    /// "hidden" or fails to load.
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

        // Runs in the page before its own script. Shows a close-up of the tower, enlarged until the tower and a small
        // gap around it fill the frame, and at most six times the size the whole 1920 by 1080 page would have. The
        // tower sits in the frame's corner that matches its corner of the page, which comes from the tower's own
        // inline position: the page sets "left" only for a left corner and "bottom" only for a bottom one. The page
        // sizes its canvas with an inline transform on every resize, so this overrides it from a style sheet with
        // !important.
        // Between changes to the tower's place, size and kind the close-up only ever pulls back, so a line that comes
        // and goes in the tower does not make the picture pump. The kind is the tower's class list: the rally
        // standings are far taller than the tower, and must not leave the tower small once they are gone.
        // With SHOWS_SETTINGS true the picture is true to the tower's settings. It keeps the tower's real distance
        // from the page's edges, and it never draws larger than actual size: one pixel of the 1920 by 1080 page on
        // one pixel of the screen, which is what a 1920 by 1080 stream shows. In a frame too small for that it draws
        // as large as fits, and frames a tower set smaller than 100% as if it were at 100%, so Size still shows. It
        // tells the app the scale it drew at as "scale:" and a number, 1 for actual size.
        // With false the tower fills the frame wherever it sits and whatever its size.
        private const string CloseUpScript = @"(function () {
  var showsSettings = SHOWS_SETTINGS;
  var MOST = 6, GAP = 20;
  var style = null, held = null, heldFor = '', told = null;
  function tell(scale) {
    var text = 'scale:' + (Math.round(scale * 1000) / 1000);
    if (text === told) return;
    told = text;
    if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage(text);
  }
  function shown() {
    var tower = document.getElementById('tower');
    var notice = document.getElementById('notice');
    if (tower && !tower.hidden) return tower;
    if (notice && !notice.hidden) return notice;
    return null;
  }
  function apply() {
    if (!style) return;
    var canvas = document.getElementById('canvas');
    var el = shown();
    if (!canvas || !el) {
      held = null;
      heldFor = '';
      return;
    }
    var w = window.innerWidth, h = window.innerHeight;
    var fit = Math.min(w / 1920, h / 1080);
    var c = canvas.getBoundingClientRect(), r = el.getBoundingClientRect();
    var k = c.width / 1920;
    if (!(fit > 0) || !(k > 0) || !(r.width > 0) || !(r.height > 0)) return;
    var right = el.style.left === '';
    var bottom = el.style.bottom !== '';
    // The tower's box on the page, in the page's own pixels.
    var L = (r.left - c.left) / k, T = (r.top - c.top) / k, R = (r.right - c.left) / k, B = (r.bottom - c.top) / k;
    // How far the tower's near edges sit from the frame's edges, and the size to make room for.
    var mx = GAP, my = GAP, tw = R - L, th = B - T;
    if (showsSettings) {
      mx = right ? 1920 - R : L;
      my = bottom ? 1080 - B : T;
      var m = /scale\(([0-9.]+)\)/.exec(el.style.transform);
      var s = m ? parseFloat(m[1]) : 1;
      if (s > 0 && s < 1) {
        tw /= s;
        th /= s;
      }
    }
    var want = Math.min(w / (fit * (mx + tw + GAP)), h / (fit * (my + th + GAP)));
    want = Math.max(1, Math.min(MOST, want));
    // The screen's pixels, not the browser's: Windows set to 150% draws three screen pixels for two of the browser's.
    var dpr = window.devicePixelRatio > 0 ? window.devicePixelRatio : 1;
    if (showsSettings) want = Math.min(want, 1 / (dpr * fit));
    var key = el.id + '|' + el.className + '|' + el.style.cssText + '|' + w + 'x' + h;
    if (key !== heldFor) {
      heldFor = key;
      held = null;
    }
    held = held === null ? want : Math.min(held, want);
    var z = fit * held;
    var x = right ? w - (mx + R) * z : (mx - L) * z;
    var y = bottom ? h - (my + B) * z : (my - T) * z;
    var css = '#canvas{transform-origin:0 0 !important;transform:translate(' + x + 'px,' + y + 'px) scale(' + z + ') !important}';
    if (style.textContent !== css) style.textContent = css;
    if (showsSettings) tell(z * dpr);
  }
  document.addEventListener('DOMContentLoaded', function () {
    style = document.createElement('style');
    document.head.appendChild(style);
    apply();
    new MutationObserver(apply).observe(document.documentElement, { attributes: true, subtree: true, attributeFilter: ['style', 'hidden'] });
    window.addEventListener('resize', apply);
    if (window.ResizeObserver) {
      var sizes = new ResizeObserver(apply);
      ['tower', 'notice'].forEach(function (id) {
        var el = document.getElementById(id);
        if (el) sizes.observe(el);
      });
    }
  });
})();";

        // Runs in the page before its own script. Puts the frame's grey checkerboard behind the transparent page, as
        // the mock-up draws it, so the picture reads as transparent. Only this picture adds it: the page the browser
        // source loads stays as it is.
        private const string CheckerScript = @"(function () {
  document.addEventListener('DOMContentLoaded', function () {
    var style = document.createElement('style');
    style.textContent = 'html{background:repeating-conic-gradient(#3a3f44 0 25%,#33383d 0 50%) 0 0/20px 20px !important}'
      + 'body{background:transparent !important}';
    document.head.appendChild(style);
  });
})();";

        // What the picture shows while it has no address.
        private const string Blank = "about:blank";

        private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(3);

        private readonly DispatcherTimer _retry;
        private PreviewBrowser? _browser;
        private Action<string> _log = _ => { };
        private CoreWebView2? _core;
        private string? _address;
        private bool _started;
        private bool _failed;
        private bool _closed;

        public TowerPicture()
        {
            InitializeComponent();
            // What shows before the page draws its checkerboard. The darker of its two greys.
            View.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x33, 0x38, 0x3d);
            _retry = new DispatcherTimer { Interval = RetryAfter };
            _retry.Tick += (s, e) =>
            {
                _retry.Stop();
                Navigate();
            };
            // With ShowsSettings the frame has no height of its own and takes all the room the picture is given.
            SizeChanged += (s, e) =>
            {
                if (e.WidthChanged && !ShowsSettings)
                    Frame.Height = Math.Round(e.NewSize.Width * 3 / 4);
            };
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible)
                    StartOnce();
            };
        }

        /// <summary>
        /// Keeps the picture true to the tower's settings: its distance from the edges shows, and it is drawn at the
        /// size it has on stream whenever the frame has the room. The frame then takes all the room the picture is
        /// given, where it otherwise is 4 by 3. For the Appearance tab. Without it the tower always fills the frame.
        /// Set in XAML, before the browser starts.
        /// </summary>
        public bool ShowsSettings { get; set; }

        /// <summary>
        /// The scale the picture drew the tower at, each time it changes: 1 for actual size, one pixel of the page on
        /// one pixel of the screen, and less in a frame too small for that. Raised only with
        /// <see cref="ShowsSettings"/>.
        /// </summary>
        public event Action<double>? ScaleChanged;

        /// <summary>Gives the picture its browser. It starts once the picture is visible.</summary>
        public void Use(PreviewBrowser browser, Action<string> log)
        {
            _browser = browser;
            _log = log;
            if (IsVisible)
                StartOnce();
        }

        /// <summary>
        /// The page to show. A new address loads at once; the same one again does nothing. Null shows a blank page and
        /// "Nothing showing".
        /// </summary>
        public void ShowAddress(string? address)
        {
            if (_closed || address == _address)
                return;
            _address = address;
            // Before the browser has started it stays shown, so it starts at its real size.
            if (_core != null)
                ShowTower(false);
            Navigate();
        }

        /// <summary>
        /// Stops the picture for good: no more retries, and the browser closes. Called when the app exits, so nothing
        /// keeps loading from the closing server or holds the preview profile open. A start still under way stops
        /// quietly.
        /// </summary>
        public void Close()
        {
            if (_closed)
                return;
            _closed = true;
            _retry.Stop();
            var core = _core;
            _core = null;
            if (core != null)
            {
                core.NavigationStarting -= OnNavigationStarting;
                core.NewWindowRequested -= OnNewWindowRequested;
                core.NavigationCompleted -= OnNavigationCompleted;
                core.WebMessageReceived -= OnMessage;
                core.ProcessFailed -= OnProcessFailed;
            }
            View.Dispose();
        }

        private void StartOnce()
        {
            if (_started || _closed || _browser == null)
                return;
            _started = true;
            _ = StartAsync(_browser);
        }

        private async Task StartAsync(PreviewBrowser browser)
        {
            try
            {
                var environment = await browser.EnvironmentAsync();
                if (_closed)
                    return;
                await View.EnsureCoreWebView2Async(environment);
                if (_closed)
                    return;
                var core = View.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreBrowserAcceleratorKeysEnabled = false;
                core.Settings.IsBuiltInErrorPageEnabled = false;
                core.NavigationStarting += OnNavigationStarting;
                core.NewWindowRequested += OnNewWindowRequested;
                core.NavigationCompleted += OnNavigationCompleted;
                core.WebMessageReceived += OnMessage;
                core.ProcessFailed += OnProcessFailed;
                await core.AddScriptToExecuteOnDocumentCreatedAsync(WatchScript);
                await core.AddScriptToExecuteOnDocumentCreatedAsync(CheckerScript);
                await core.AddScriptToExecuteOnDocumentCreatedAsync(
                    CloseUpScript.Replace("SHOWS_SETTINGS", ShowsSettings ? "true" : "false"));
                if (_closed)
                    return;
                _core = core;
                if (_address == null)
                    ShowTower(false);
                Navigate();
            }
            catch (Exception e)
            {
                // Closing the picture mid-start disposes the browser under the awaits. That is no failure.
                if (_closed)
                    return;
                _log("Picture: the browser could not start: " + e);
                Fail(PreviewBrowser.Reason(e));
            }
        }

        // The picture shows the tower's own page and nothing else, or a blank page while it has no address.
        private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
        {
            var allowed = _address == null
                ? e.Uri == Blank
                : e.Uri.StartsWith(_address, StringComparison.OrdinalIgnoreCase);
            if (!allowed)
                e.Cancel = true;
        }

        private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e) => e.Handled = true;

        private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.IsSuccess || _address == null)
                return;
            // The tower's web server is not up yet, or another program holds its port. Try again shortly.
            ShowTower(false);
            _retry.Stop();
            _retry.Start();
        }

        private void Navigate()
        {
            if (_closed || _core == null || _failed)
                return;
            try
            {
                _core.Navigate(_address ?? Blank);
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
            if (PictureScale.TryRead(message, out var scale))
            {
                ScaleChanged?.Invoke(scale);
                return;
            }
            // Only these two change what shows. Anything else from the page is ignored.
            if (message == "shown" || message == "hidden")
                ShowTower(message == "shown");
        }

        private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
        {
            if (_closed)
                return;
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
            if (_failed || _closed)
                return;
            View.Visibility = shown ? Visibility.Visible : Visibility.Hidden;
            Placeholder.Visibility = shown ? Visibility.Hidden : Visibility.Visible;
        }

        private void Fail(string text)
        {
            if (_closed)
                return;
            _failed = true;
            _retry.Stop();
            View.Visibility = Visibility.Collapsed;
            Placeholder.Text = text;
            Placeholder.Visibility = Visibility.Visible;
        }
    }
}
