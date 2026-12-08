using System;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.App.Views;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Time;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Windows;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// The app on the UI thread: builds the runner with its Windows parts, opens the window, starts the runner, and
    /// runs every exit. The exit asks first, except when Windows shuts down or signs out. Every exit hands the tower
    /// over through <see cref="AppRunner.StopAsync"/>; <see cref="Program"/> drops the running signal after that.
    /// <para>
    /// Nothing here shows a message box. A failure at start-up goes to the log and ends the app.
    /// </para>
    /// </summary>
    [SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
        Justification = "The exit is asynchronous and the app object lives until the process ends. ExitCoreAsync disposes the wake signal.")]
    internal sealed partial class App : Application
    {
        /// <summary>The longest Windows' shutdown waits for the hand-over before the app lets it go on.</summary>
        private static readonly TimeSpan SessionEndWait = TimeSpan.FromSeconds(10);

        private readonly PluginPaths _paths;
        private readonly DailyLog _log;
        private readonly CrashLog _crashes;
        private AppRunner? _runner;
        private MainWindow? _window;
        private AppWakeSignal? _wake;
        private ExitWindow? _exitQuestion;
        private Task? _exit;
        private bool _sessionEnding;

        public App(PluginPaths paths, DailyLog log, CrashLog crashes)
        {
            _paths = paths;
            _log = log;
            _crashes = crashes;
            // The exception is not marked handled, so the app still ends, with the cause in the log.
            DispatcherUnhandledException += (s, e) => _crashes.Write("on the UI thread", e.Exception);
            SessionEnding += OnSessionEnding;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            try
            {
                Start();
            }
            catch (Exception ex)
            {
                _crashes.Write("at start-up", ex);
                // The window may be up already. It closes without the exit question.
                if (_window != null)
                    _window.AllowClose = true;
                Shutdown(1);
            }
        }

        private void Start()
        {
            var assembly = typeof(App).Assembly;
            var release = BuildVersion.ReleaseOf(assembly);
            // Neither client follows redirects. A redirect would carry the refresh cookie, set by hand on the renewal, to
            // whatever host RaceNet's answer named. The same as the plugin.
            var raceNet = new HttpRaceNetTransport(
                new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) });
            var tokens = new RaceNetTokenProvider(
                new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) },
                SystemClock.Instance);
            var notifier = new AppNotifier(_log.Write);
            var runner = new AppRunner(new AppRunnerParts(_paths, raceNet, tokens, new DpapiProtector(), new WindowsGameFolders(_log.Write),
                new ProcessCheck(_log.Write), new SimHubFinder(), notifier, _log.Write)
            {
                SignInBrowser = new AppWebViewSignInBrowser(_paths.BrowserProfileFolder, _log.Write),
                VersionLine = release == null ? BuildVersion.Of(assembly) : release + " (" + BuildVersion.Of(assembly) + ")",
                ReleaseVersion = release,
            });
            _runner = runner;

            var window = new MainWindow(new AppViewContext(runner, new PreviewBrowser(_paths.AppPreviewProfileFolder, _log.Write), _log.Write),
                RequestExit);
            _window = window;
            MainWindow = window;
            window.BringOpenQuestionForward = BringOpenQuestionForward;
            notifier.BringBack = window.ShowFromTray;
            window.Open();

            try
            {
                // Runs on a thread pool thread, so it only hands the work over.
                _wake = new AppWakeSignal(() => Dispatcher.BeginInvoke(new Action(OnWoken)));
            }
            catch (Exception ex)
            {
                // A wake signal left by an elevated copy refuses this one. The app runs on; a second copy just exits.
                _log.Write("Wake signal: not listening, " + ex.GetType().Name + ": " + ex.Message);
            }

            _ = StartRunnerAsync(runner);
        }

        private async Task StartRunnerAsync(AppRunner runner)
        {
            try
            {
                await runner.StartAsync();
            }
            catch (Exception e)
            {
                _crashes.Write("while starting the tower", e);
            }
        }

        /// <summary>A second copy of the app started.</summary>
        private void OnWoken()
        {
            _log.Write("Another copy of the app was started. Showing this one.");
            _window?.ShowFromTray();
        }

        /// <summary>Brings the open exit question to the front. False when no question is open.</summary>
        private bool BringOpenQuestionForward()
        {
            var question = _exitQuestion;
            if (question == null)
                return false;
            if (question.WindowState == WindowState.Minimized)
                question.WindowState = WindowState.Normal;
            question.Activate();
            return true;
        }

        /// <summary>X, Alt+F4 and Exit in the tray menu: asks, then exits.</summary>
        private void RequestExit()
        {
            if (_exit != null)
                return;
            if (BringOpenQuestionForward())
                return;
            var question = new ExitWindow();
            if (_window != null && _window.IsVisible)
            {
                // The window's taskbar button covers its question. From the tray, the question has a button of its own.
                question.Owner = _window;
                question.ShowInTaskbar = false;
                question.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            _exitQuestion = question;
            bool? answer;
            try
            {
                answer = question.ShowDialog();
            }
            finally
            {
                _exitQuestion = null;
            }
            if (answer == true)
                _ = ExitAsync("The Driver chose Exit.");
        }

        /// <summary>Windows shuts down or signs out: the same exit, without the question, before Windows goes on.</summary>
        private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
        {
            _sessionEnding = true;
            _exitQuestion?.Close();
            var exit = ExitAsync("Windows is " + (e.ReasonSessionEnding == ReasonSessionEnding.Shutdown ? "shutting down." : "signing out."));
            if (exit.IsCompleted)
                return;
            // The hand-over needs this thread now and then, so it keeps running while this waits. WPF ends the app
            // when this handler returns.
            var frame = new DispatcherFrame();
            var timeout = new DispatcherTimer(SessionEndWait, DispatcherPriority.Send, (s, a) => frame.Continue = false, Dispatcher);
            exit.ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() => frame.Continue = false)), TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
            timeout.Stop();
            if (!exit.IsCompleted)
                _log.Write("Exit: Windows could not wait any longer for the hand-over.");
        }

        private Task ExitAsync(string why) => _exit ??= ExitCoreAsync(why);

        private async Task ExitCoreAsync(string why)
        {
            _log.Write("Exit: " + why);
            try
            {
                _window?.SavePlace();
                _window?.PrepareForExit();
            }
            catch (Exception e)
            {
                _log.Write("Exit: could not put the window away: " + e);
            }
            try
            {
                _wake?.Dispose();
            }
            catch (Exception e)
            {
                _log.Write("Exit: could not stop the wake signal: " + e.GetType().Name + ": " + e.Message);
            }
            if (_runner != null)
            {
                try
                {
                    await _runner.StopAsync();
                }
                catch (Exception e)
                {
                    _crashes.Write("during the exit", e);
                }
            }
            try
            {
                // A notification from the last minute would otherwise leave its icon behind.
                WindowsNotification.DisposeAll();
            }
            catch (Exception e)
            {
                _log.Write("Exit: could not take the notification icons away: " + e.GetType().Name + ": " + e.Message);
            }
            // While Windows shuts down, WPF ends the app itself once the shutdown handler returns.
            if (!_sessionEnding)
                Shutdown(0);
        }
    }
}
