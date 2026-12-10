using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// The app's sign-in window on WebView2, a copy of the plugin's adapter built against the app's own, newer WebView2.
    /// It shares the plugin's browser profile under %LOCALAPPDATA%\WrcRivalOverlay\browser, so signing in or out in one
    /// host does so in both. It
    /// loads EA's sign-in page for RaceNet and reads the refresh cookie once racenet.com has loaded signed in, so the
    /// Driver's password stays inside the browser. All the deciding is in <see cref="SignInPageWatch"/> and
    /// <see cref="SignInSession"/>. This only drives WebView2.
    /// <para>
    /// Every WebView2 call runs on the app's UI thread inside a try block. A failure ends as a
    /// <see cref="BrowserOutcome"/> with the reason and a log line starting <c>WebView2: </c>, never as an exception. Logged addresses carry host and path only, never the query, which holds the OAuth code.
    /// </para>
    /// </summary>
    internal sealed class AppWebViewSignInBrowser : ISignInBrowser
    {
        private readonly string _profileFolder;
        private readonly Action<string> _log;
        private Task<CoreWebView2Environment>? _environment;
        private bool _described;

        public AppWebViewSignInBrowser(string profileFolder, Action<string> log)
        {
            _profileFolder = profileFolder;
            _log = log;
        }

        public Task<BrowserOutcome> SignInAsync(Func<string, Task<bool>> accept, CancellationToken cancellationToken) =>
            OnUi("the sign-in window", () => RunWindowAsync(accept, cancellationToken), BrowserOutcome.Failed);

        public Task<BrowserOutcome> RenewSilentlyAsync(Func<string, Task<bool>> accept, CancellationToken cancellationToken) =>
            OnUi("silent renewal", () => RunHiddenAsync(core =>
                SignInPageWatch.RunAsync(new Page(core, null), accept, silent: true, SystemClock.Instance, _log, cancellationToken)), BrowserOutcome.Failed);

        public Task<string?> ClearAsync(CancellationToken cancellationToken) =>
            OnUi<string?>("clearing the profile", async () =>
            {
                if (!Directory.Exists(_profileFolder))
                {
                    _log("WebView2: no profile to clear at " + _profileFolder + ".");
                    return null;
                }
                return await RunHiddenAsync<string?>(async core =>
                {
                    core.CookieManager.DeleteAllCookies();
                    await core.Profile.ClearBrowsingDataAsync();
                    _log("WebView2: cleared cookies and site data in " + _profileFolder + ".");
                    return null;
                });
            }, reason => reason);

        private async Task<BrowserOutcome> RunWindowAsync(Func<string, Task<bool>> accept, CancellationToken cancellationToken)
        {
            var environment = await EnvironmentAsync();
            var window = new SignInWindow();
            try
            {
                var owner = Application.Current?.MainWindow;
                if (owner != null && owner.IsVisible)
                {
                    window.Owner = owner;
                    window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                }
            }
            catch (Exception e)
            {
                _log("WebView2: could not put the sign-in window over the app's window: " + e.GetType().Name);
            }
            window.Show();
            try
            {
                await window.View.EnsureCoreWebView2Async(environment);
                var core = window.View.CoreWebView2;
                Hook(core, "window");
                core.SourceChanged += (s, e) => window.ShowAddress(SignInPage.AddressLine(PageOf(core)));
                window.Say("Sign in with your EA account. This window closes by itself when RaceNet is signed in.");
                core.Navigate(SignInPageWatch.SignInUrl);
                return await SignInPageWatch.RunAsync(new Page(core, window), accept, silent: false, SystemClock.Instance, _log, cancellationToken);
            }
            catch (Exception e) when (window.IsClosed && !cancellationToken.IsCancellationRequested)
            {
                // Closing the window while WebView2 starts can fail the start. That is the Driver closing it.
                _log("WebView2: the window was closed while " + e.GetType().Name + " was raised.");
                return BrowserOutcome.Closed;
            }
            finally
            {
                if (!window.IsClosed)
                    window.Close();
            }
        }

        /// <summary>Runs <paramref name="work"/> against a WebView2 in this profile that is never shown.</summary>
        private async Task<T> RunHiddenAsync<T>(Func<CoreWebView2, Task<T>> work)
        {
            var environment = await EnvironmentAsync();
            var host = new Window { Width = 1, Height = 1, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None };
            CoreWebView2Controller? controller = null;
            try
            {
                var handle = new WindowInteropHelper(host).EnsureHandle();
                controller = await environment.CreateCoreWebView2ControllerAsync(handle);
                controller.IsVisible = false;
                Hook(controller.CoreWebView2, "hidden");
                return await work(controller.CoreWebView2);
            }
            finally
            {
                try
                {
                    controller?.Close();
                    host.Close();
                }
                catch (Exception e)
                {
                    _log("WebView2: closing the hidden browser failed: " + e.GetType().Name + ": " + e.Message);
                }
            }
        }

        private Task<CoreWebView2Environment> EnvironmentAsync()
        {
            if (!_described)
            {
                _described = true;
                Describe();
            }
            var environment = _environment;
            if (environment == null || environment.IsFaulted || environment.IsCanceled)
                environment = _environment = CreateEnvironmentAsync();
            return environment;
        }

        private async Task<CoreWebView2Environment> CreateEnvironmentAsync()
        {
            Directory.CreateDirectory(_profileFolder);
            var environment = await CoreWebView2Environment.CreateAsync(null, _profileFolder);
            _log("WebView2: browser " + environment.BrowserVersionString + " started with the profile in " + _profileFolder + ".");
            return environment;
        }

        /// <summary>Logs what WebView2 is in play, once, so a failure on the PC can be read from the log.</summary>
        private void Describe()
        {
            try
            {
                var assembly = typeof(CoreWebView2Environment).Assembly;
                _log("WebView2: Microsoft.Web.WebView2.Core " + assembly.GetName().Version + " from " + assembly.Location
                     + ", " + (Environment.Is64BitProcess ? "64" : "32") + "-bit app.");
            }
            catch (Exception e)
            {
                _log("WebView2: could not describe the WebView2 assembly: " + e.GetType().Name);
            }
        }

        private void Hook(CoreWebView2 core, string which)
        {
            core.NavigationCompleted += (s, e) =>
                _log("WebView2: " + which + " loaded " + SignInPageWatch.Describe(PageOf(core)) + (e.IsSuccess ? "" : ", failed with " + e.WebErrorStatus) + ".");
            core.ProcessFailed += (s, e) => _log("WebView2: " + which + " browser process failed: " + e.ProcessFailedKind + ".");
            // Only HTTPS pages load, so a link cannot take the window to plain HTTP, a file or another program.
            core.NavigationStarting += (s, e) =>
            {
                if (SignInPage.MayLoad(e.Uri))
                    return;
                e.Cancel = true;
                _log("WebView2: " + which + " refused to load a page that is not HTTPS, " + Scheme(e.Uri) + ".");
            };
            // EA may open a second window, for instance for a social sign-in. Keep it in this one.
            core.NewWindowRequested += (s, e) =>
            {
                e.Handled = true;
                if (SignInPage.MayLoad(e.Uri))
                    core.Navigate(e.Uri);
                else
                    _log("WebView2: " + which + " refused to open a page that is not HTTPS, " + Scheme(e.Uri) + ".");
            };
        }

        /// <summary>
        /// Runs <paramref name="work"/> on the app's UI thread, where WebView2 has to live, and turns every failure into
        /// a logged reason. Never waits for the UI thread.
        /// </summary>
        private Task<T> OnUi<T>(string what, Func<Task<T>> work, Func<string, T> failed)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null)
            {
                _log("WebView2: " + what + " failed: there is no WPF dispatcher.");
                return Task.FromResult(failed("there is no WPF dispatcher"));
            }
            return dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    return await work();
                }
                catch (OperationCanceledException)
                {
                    _log("WebView2: " + what + " was cancelled.");
                    throw;
                }
                catch (Exception e)
                {
                    var reason = Reason(e);
                    _log("WebView2: " + what + " failed: " + e);
                    return failed(reason);
                }
            }, DispatcherPriority.Normal).Task.Unwrap();
        }

        private static string Reason(Exception e)
        {
            if (e is WebView2RuntimeNotFoundException)
                return "the WebView2 runtime is not installed. Install the Evergreen runtime from https://go.microsoft.com/fwlink/p/?LinkId=2124703";
            if (e is DllNotFoundException || e is BadImageFormatException || e is FileNotFoundException || e is FileLoadException)
                return "WebView2 could not be loaded (" + e.GetType().Name + "). The app's WebView2 files may be missing";
            return "WebView2 failed (" + e.GetType().Name + ": " + e.Message + ")";
        }

        private static Uri? PageOf(CoreWebView2 core)
        {
            try
            {
                return Uri.TryCreate(core.Source, UriKind.Absolute, out var page) ? page : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The scheme alone, for the log. The rest of a refused address could hold anything.</summary>
        private static string Scheme(string? address) =>
            Uri.TryCreate(address, UriKind.Absolute, out var page) ? page.Scheme + ":" : "no address";

        private static BrowserCookie ToBrowserCookie(CoreWebView2Cookie cookie) =>
            new BrowserCookie(cookie.Name, cookie.Value, cookie.Domain,
                cookie.IsSession ? (DateTimeOffset?)null : new DateTimeOffset(cookie.Expires.ToUniversalTime()));

        /// <summary>A WebView2 page as <see cref="SignInPageWatch"/> sees it, in the window or hidden.</summary>
        private sealed class Page : ISignInPage
        {
            private readonly CoreWebView2 _core;
            private readonly SignInWindow? _window;

            public Page(CoreWebView2 core, SignInWindow? window)
            {
                _core = core;
                _window = window;
            }

            public Uri? Source => PageOf(_core);

            public bool IsClosed => _window != null && _window.IsClosed;

            public void Navigate(string address) => _core.Navigate(address);

            public async Task<IReadOnlyList<BrowserCookie>> GetCookiesAsync() =>
                (await _core.CookieManager.GetCookiesAsync(SignInPageWatch.CookieUrl)).Select(ToBrowserCookie).ToList();

            public void Say(string line) => _window?.Say(line);
        }
    }
}
