using System;
using System.Diagnostics.CodeAnalysis;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.App.Views;
using FluentWindow = Wpf.Ui.Controls.FluentWindow;
using Forms = System.Windows.Forms;
using ImageIcon = Wpf.Ui.Controls.ImageIcon;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// The app's window: four tabs, Windows' light or dark look, the size and place it had last time, and the tray
    /// while minimised. It reads the runner's status on the UI thread each time the runner says it changed, and hands
    /// it to the tabs and the tray. Closing it asks first, through the exit question the app shows.
    /// </summary>
    [SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
        Justification = "A window is closed, not disposed. PrepareForExit disposes the tray icon at the start of every exit.")]
    internal sealed partial class MainWindow : FluentWindow
    {
        private readonly AppViewContext _context;
        private readonly Action _requestExit;
        private readonly IAppView[] _views;
        private readonly FrameworkElement[] _viewElements;
        private readonly TrayIcon _tray;

        // 1 while a refresh waits on the dispatcher, so a burst of changes makes one refresh.
        private int _refreshQueued;
        private bool _inTray;

        // Normal or maximised: what the window goes back to from the tray.
        private WindowState _shownState = WindowState.Normal;

        /// <param name="requestExit">Asks the exit question. X, Alt+F4 and the tray's Exit all come here.</param>
        public MainWindow(AppViewContext context, Action requestExit)
        {
            _context = context;
            _requestExit = requestExit;
            InitializeComponent();
            WindowTheme.Settled += ShowThemeSwitch;
            WindowTheme.Follow(this, context.Runner.Status.AppSettings.Theme);
            _viewElements = new FrameworkElement[] { DashboardView, TowerView, AppearanceView, MoreView };
            _views = new IAppView[] { DashboardView, TowerView, AppearanceView, MoreView };
            foreach (var view in _views)
                view.Attach(context);
            var titleIcon = AppIcon.Load(32, context.Log);
            if (titleIcon != null)
                AppTitleBar.Icon = new ImageIcon { Source = titleIcon, Width = 16, Height = 16 };
            _tray = new TrayIcon(ShowFromTray, on =>
            {
                // While the app does not serve the tower nothing changes and no status follows, so show it again now.
                _context.Runner.SetTowerOn(on);
                Refresh();
            }, requestExit, context.Log);
            SourceInitialized += (s, e) =>
            {
                var trayIcon = AppIcon.Load(SystemParameters.SmallIconWidth * AppIcon.Scale(this), context.Log);
                if (trayIcon != null)
                    _tray.SetIcon(trayIcon);
            };
            context.Runner.StatusChanged += OnStatusChanged;
            Refresh();
        }

        /// <summary>Set when the app exits, so closing no longer asks.</summary>
        public bool AllowClose { get; set; }

        // The switch changes the window to the other mode and app.json remembers it. A click back to Windows' own mode
        // is remembered as nothing, and the window follows Windows again.
        private void ThemeSwitch_Click(object sender, RoutedEventArgs e)
        {
            var saved = WindowTheme.Switch();
            _context.Runner.ChangeAppSettings(s => s.Theme = saved);
            _context.Log("Window: " + (saved == null ? "follows Windows' light or dark mode again." : "set to " + saved + " mode."));
        }

        // The switch shows where a click leads: a moon while the window is light, a sun while it is dark.
        private void ShowThemeSwitch()
        {
            var dark = WindowTheme.IsDark;
            ThemeSwitchIcon.Symbol = dark ? SymbolRegular.WeatherSunny24 : SymbolRegular.WeatherMoon24;
            var name = dark ? "Switch to light mode" : "Switch to dark mode";
            ThemeSwitch.ToolTip = name;
            AutomationProperties.SetName(ThemeSwitch, name);
        }

        /// <summary>
        /// Brings the exit question forward when it is open, and says whether it was. Set by the app. While the question
        /// is open, the tray icon, a notification and a second copy show it instead of the window.
        /// </summary>
        public Func<bool>? BringOpenQuestionForward { get; set; }

        /// <summary>Shows the window where it was last time, or in the middle of the first screen.</summary>
        public void Open()
        {
            var saved = _context.Runner.Status.AppSettings;
            var place = WindowPlace.Fit(saved, WorkAreas(_context.Log), MinWidth, MinHeight);
            if (place == null)
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            else
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = place.Left;
                Top = place.Top;
                Width = place.Width;
                Height = place.Height;
            }
            if (saved.WindowMaximized)
            {
                _shownState = WindowState.Maximized;
                WindowState = WindowState.Maximized;
            }
            Show();
            Activate();
        }

        /// <summary>Brings the window back from the tray, or to the front, for the tray icon, a notification and a second copy.</summary>
        public void ShowFromTray()
        {
            if (AllowClose || BringOpenQuestionForward?.Invoke() == true)
                return;
            if (_inTray)
            {
                _inTray = false;
                _tray.Hide();
                Show();
                _context.Runner.SetInTray(false);
            }
            if (WindowState == WindowState.Minimized)
                WindowState = _shownState;
            // Windows lets a program take the front only now and then. Being on top for a moment does it.
            Topmost = true;
            Topmost = false;
            Activate();
        }

        /// <summary>Stores the size and place for next time. The runner writes <c>app.json</c>, and its exit flushes it.</summary>
        public void SavePlace()
        {
            var bounds = RestoreBounds;
            if (bounds.IsEmpty || double.IsInfinity(bounds.Width) || double.IsInfinity(bounds.Height))
                return;
            var maximized = WindowState == WindowState.Maximized
                            || (WindowState == WindowState.Minimized && _shownState == WindowState.Maximized);
            _context.Runner.ChangeAppSettings(s =>
            {
                s.WindowLeft = bounds.Left;
                s.WindowTop = bounds.Top;
                s.WindowWidth = bounds.Width;
                s.WindowHeight = bounds.Height;
                s.WindowMaximized = maximized;
            });
        }

        /// <summary>
        /// The start of the exit: no more status, no tray icon, the live pictures closed, and the window out of sight. A
        /// status already on its way to this thread finds the window closing and shows nothing.
        /// </summary>
        public void PrepareForExit()
        {
            if (AllowClose)
                return;
            AllowClose = true;
            _context.Runner.StatusChanged -= OnStatusChanged;
            _tray.Dispose();
            foreach (var view in _views)
            {
                try
                {
                    view.Close();
                }
                catch (Exception e)
                {
                    // The exit goes on whatever a view leaves behind.
                    _context.Log("Window: closing " + view.GetType().Name + " failed: " + e);
                }
            }
            Hide();
        }

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            if (WindowState == WindowState.Minimized)
                GoToTray();
            else
                _shownState = WindowState;
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                Dispatcher.BeginInvoke(_requestExit);
            }
            base.OnClosing(e);
        }

        private void GoToTray()
        {
            if (_inTray || AllowClose || !IsVisible)
                return;
            SavePlace();
            if (!_tray.Show())
            {
                // Without an icon the window could not come back, so it stays on the taskbar.
                _context.Log("Window: the tray icon did not appear, so the window stays on the taskbar.");
                return;
            }
            _inTray = true;
            Hide();
            _context.Runner.SetInTray(true);
        }

        /// <summary>Comes from any thread. Hands the work to the UI thread without waiting.</summary>
        private void OnStatusChanged()
        {
            if (Interlocked.Exchange(ref _refreshQueued, 1) == 1)
                return;
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Refresh));
        }

        private void Refresh()
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            if (AllowClose)
                return;
            var status = _context.Runner.Status;
            foreach (var view in _views)
                view.Show(status);
            _tray.Update(status);
        }

        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Raised once while the window is built, before the views exist.
            if (!ReferenceEquals(e.Source, Tabs) || _viewElements == null)
                return;
            for (var i = 0; i < _viewElements.Length; i++)
                _viewElements[i].Visibility = i == Tabs.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Each screen's area without the taskbar, in WPF units, the main screen first.</summary>
        private static IReadOnlyList<WindowBounds> WorkAreas(Action<string> log)
        {
            try
            {
                var primary = Forms.Screen.PrimaryScreen;
                // WPF counts in units of 1/96 inch on the main screen's scaling; the screen list counts pixels.
                var scale = primary != null && SystemParameters.PrimaryScreenWidth > 0
                    ? primary.Bounds.Width / SystemParameters.PrimaryScreenWidth
                    : 1;
                if (double.IsNaN(scale) || scale <= 0)
                    scale = 1;
                return Forms.Screen.AllScreens
                    .OrderBy(s => s.Primary ? 0 : 1)
                    .Select(s => new WindowBounds(s.WorkingArea.Left / scale, s.WorkingArea.Top / scale,
                        s.WorkingArea.Width / scale, s.WorkingArea.Height / scale))
                    .ToList();
            }
            catch (Exception e)
            {
                log("Window: could not list the screens: " + e.GetType().Name + ": " + e.Message);
                return Array.Empty<WindowBounds>();
            }
        }
    }
}
