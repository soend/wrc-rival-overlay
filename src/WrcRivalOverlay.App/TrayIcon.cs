using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Host;
using NotifyIcon = Wpf.Ui.Tray.Controls.NotifyIcon;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// The tray icon, through WPF UI's tray package. It shows only while the window sits in the tray. A click brings the
    /// window back; the right button opens the menu: the status row's headline with its coloured mark, Open, Tower on
    /// and Exit. UI thread only.
    /// <para>
    /// WPF UI's icon is a control that registers itself when drawn. This one is never put in a window, so it is
    /// registered and removed by hand. Each registration makes a small hidden window of WPF UI's own that stays until
    /// the app exits.
    /// </para>
    /// <para>
    /// A left click only calls <c>open</c>. WPF UI would also bring up and focus the application's main window after
    /// every left click, even while the exit question is open from the tray and should take the click. So that is
    /// switched off (see <see cref="StopFocusOnLeftClick"/>), and <c>open</c> does all of it.
    /// </para>
    /// </summary>
    internal sealed class TrayIcon : IDisposable
    {
        // Windows takes 127 characters of tooltip from WPF UI's icon.
        private const int TooltipLength = 127;

        private readonly NotifyIcon _icon;
        private readonly MenuItem _headline;
        private readonly Ellipse _mark;
        private readonly MenuItem _towerOn;
        private bool _disposed;

        /// <param name="open">Open, and a click on the icon.</param>
        /// <param name="setTowerOn">Tower on, with its new tick.</param>
        /// <param name="exit">Exit, which asks first.</param>
        /// <param name="log">One line for the app's log.</param>
        public TrayIcon(Action open, Action<bool> setTowerOn, Action exit, Action<string> log)
        {
            _mark = new Ellipse { Width = 10, Height = 10 };
            _mark.SetResourceReference(Shape.FillProperty, "SystemFillColorAttentionBrush");
            // A disabled item only greys its text, so the mark keeps its colour.
            _headline = new MenuItem { Header = AppStatus.Name, Icon = _mark, IsEnabled = false };
            var openItem = new MenuItem { Header = "Open", FontWeight = FontWeights.SemiBold };
            openItem.Click += (s, e) => open();
            _towerOn = new MenuItem { Header = "Tower on", IsCheckable = true };
            _towerOn.Click += (s, e) => setTowerOn(_towerOn.IsChecked);
            var exitItem = new MenuItem { Header = "Exit" };
            // After the menu has closed, so the question opens on its own.
            exitItem.Click += (s, e) => Application.Current?.Dispatcher.BeginInvoke(exit);
            var menu = new ContextMenu();
            menu.Items.Add(_headline);
            menu.Items.Add(new Separator());
            menu.Items.Add(openItem);
            menu.Items.Add(_towerOn);
            menu.Items.Add(new Separator());
            menu.Items.Add(exitItem);
            // Until SetIcon, WPF UI shows the exe's own icon.
            _icon = new NotifyIcon { TooltipText = AppStatus.Name, Menu = menu, MenuOnRightClick = true, FocusOnLeftClick = false };
            _icon.LeftClick += (s, e) => open();
            StopFocusOnLeftClick(_icon, log);
        }

        /// <summary>
        /// Turns off WPF UI's own focusing on a left click. In WPF UI 4.3.0 the icon's <c>FocusOnLeftClick</c> reaches
        /// the part that handles clicks only when the icon is drawn, and this icon never is. So the flag is set on that
        /// part directly, a private field of the icon. If a later WPF UI moves it, the log says so, and a left click
        /// still opens the window, with WPF UI focusing it too.
        /// </summary>
        private static void StopFocusOnLeftClick(NotifyIcon icon, Action<string> log)
        {
            try
            {
                var manager = typeof(NotifyIcon).GetField("internalNotifyIconManager", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.GetValue(icon);
                var flag = manager?.GetType().GetProperty("FocusOnLeftClick", BindingFlags.Instance | BindingFlags.Public);
                if (flag == null || flag.PropertyType != typeof(bool) || !flag.CanWrite)
                {
                    log("Tray: could not stop WPF UI focusing the window on a click. The exit question may open behind it.");
                    return;
                }
                flag.SetValue(manager, false);
            }
            catch (Exception e) when (e is TargetException || e is MemberAccessException || e is ArgumentException || e is TargetInvocationException)
            {
                log("Tray: could not stop WPF UI focusing the window on a click: " + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>The picture in the tray, sized for the screen's scaling.</summary>
        public void SetIcon(ImageSource icon) => _icon.Icon = icon;

        /// <summary>Puts the icon in the tray. Needs the app's main window to have its handle. False if it did not appear.</summary>
        public bool Show()
        {
            if (!_disposed && !_icon.IsRegistered)
                _icon.Register();
            return _icon.IsRegistered;
        }

        /// <summary>Takes the icon out of the tray.</summary>
        public void Hide()
        {
            if (_icon.IsRegistered)
                _icon.Unregister();
        }

        /// <summary>Follows the status: the tooltip, the menu's headline and mark, and the tick on Tower on.</summary>
        public void Update(AppStatus status)
        {
            var tooltip = status.TrayTooltip;
            if (tooltip.Length > TooltipLength)
                tooltip = tooltip.Substring(0, TooltipLength - 1) + "…";
            if (_icon.TooltipText != tooltip)
                _icon.TooltipText = tooltip;
            _headline.Header = status.Row.Headline;
            _mark.SetResourceReference(Shape.FillProperty, StatusColors.Mark(status.Row.Tone));
            _towerOn.IsChecked = status.Settings.TowerOn;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _icon.Dispose();
        }
    }

    /// <summary>The theme's colour names for a status tone, the same in the window and the tray menu.</summary>
    internal static class StatusColors
    {
        /// <summary>The solid colour of a mark.</summary>
        public static string Mark(StatusTone tone)
        {
            switch (tone)
            {
                case StatusTone.Live:
                    return "SystemFillColorSuccessBrush";
                case StatusTone.Problem:
                    return "SystemFillColorCautionBrush";
                default:
                    return "SystemFillColorAttentionBrush";
            }
        }

        /// <summary>The glyph on a status mark, as the mock-up draws it.</summary>
        public static string Glyph(StatusTone tone)
        {
            switch (tone)
            {
                case StatusTone.Live:
                    return "✓";
                case StatusTone.Problem:
                    return "!";
                default:
                    return "i";
            }
        }

        /// <summary>The colour behind the status row. WPF UI's own one for this tone is almost the card's grey.</summary>
        public static string Background(StatusTone tone)
        {
            switch (tone)
            {
                case StatusTone.Live:
                    return "SystemFillColorSuccessBackgroundBrush";
                case StatusTone.Problem:
                    return "SystemFillColorCautionBackgroundBrush";
                default:
                    return "StatusInfoBackgroundBrush";
            }
        }

        /// <summary>The colour of a ready check mark.</summary>
        public static string Ready(ReadyMark mark)
        {
            switch (mark)
            {
                case ReadyMark.Fine:
                    return "SystemFillColorSuccessBrush";
                case ReadyMark.NeedsAttention:
                    return "SystemFillColorCautionBrush";
                default:
                    return "WaitingMarkBrush";
            }
        }

        /// <summary>The colour of the glyph on a ready check mark: white on the grey one, the inverse text on the others.</summary>
        public static string ReadyGlyph(ReadyMark mark) =>
            mark == ReadyMark.Waiting ? "WaitingMarkGlyphBrush" : "TextFillColorInverseBrush";
    }
}
