using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Shapes;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Windows;

namespace WrcRivalOverlay.App.Views
{
    /// <summary>
    /// The Dashboard tab: the status row with its button, the update banner, the pinned club and the Time Trial
    /// surface in <see cref="BoardChoices"/>, Tower on, the ready check, the browser
    /// source address, and the live picture of the tower with Show test tower. It shows what <see cref="AppStatus"/>
    /// says and hands each click to the runner. Log lines start with <c>Dashboard: </c>.
    /// </summary>
    internal sealed partial class DashboardView : UserControl, IAppView
    {
        private AppViewContext? _context;
        private AppStatus? _status;

        // While an action the Dashboard started runs, its button stays disabled.
        private bool _rowButtonBusy;
        private bool _signOutBusy;
        private bool _removeBusy;

        // The narrowest the picture gets in a window too low for it.
        private const double NarrowestPicture = 200;

        public DashboardView()
        {
            InitializeComponent();
            Columns.SizeChanged += (s, e) => FitPicture();
            TestCard.SizeChanged += (s, e) => FitPicture();
        }

        /// <summary>
        /// The picture is 4 by 3 and as wide as its column, and it sits outside any scrolling. In a window much wider
        /// than it is tall it would push Show test tower out of the bottom, so it gets no wider than the height left
        /// above that card allows.
        /// </summary>
        private void FitPicture()
        {
            var room = Columns.ActualHeight - TestCard.ActualHeight - TestCard.Margin.Top;
            Picture.MaxWidth = room > 0 ? Math.Max(NarrowestPicture, Math.Floor(room * 4 / 3)) : double.PositiveInfinity;
        }

        public void Attach(AppViewContext context)
        {
            _context = context;
            Choices.Attach(context);
            Picture.Use(context.PreviewBrowser, context.Log);
        }

        public void Show(AppStatus status)
        {
            _status = status;
            var row = status.Row;
            Headline.Text = row.Headline;
            SecondLine.Text = row.SecondLine;
            SecondLine.Visibility = row.SecondLine.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            RowBorder.SetResourceReference(Border.BackgroundProperty, StatusColors.Background(row.Tone));
            RowMark.SetResourceReference(Shape.FillProperty, StatusColors.Mark(row.Tone));
            RowGlyph.Text = StatusColors.Glyph(row.Tone);
            var buttonText = ButtonText(row.Button);
            RowButton.Content = buttonText;
            RowButton.Visibility = buttonText == null ? Visibility.Collapsed : Visibility.Visible;
            RowButton.IsEnabled = !_rowButtonBusy && (row.Button != StatusButton.SignIn || status.CanSignIn);

            var update = status.Update;
            UpdateBanner.Visibility = update == null ? Visibility.Collapsed : Visibility.Visible;
            UpdateText.Text = update == null ? "" : UpdateChecker.NoticeTitle(update) + ".";

            Choices.Show(status);
            TowerOn.IsChecked = status.Settings.TowerOn;

            ShowLine(status.RaceNet, RaceNetMark, RaceNetGlyph, RaceNetText);
            // Signed in while another program holds the web port, Sign out shows but cannot be used.
            SignOut.Visibility = status.IsSignedIn || status.CanSignOut || _signOutBusy ? Visibility.Visible : Visibility.Collapsed;
            SignOut.IsEnabled = status.CanSignOut && !_signOutBusy;
            ShowLine(status.Telemetry, TelemetryMark, TelemetryGlyph, TelemetryText);
            TelemetryProblem.Text = status.ConfigWriteProblem ?? "";
            TelemetryProblem.Visibility = status.ConfigWriteProblem == null ? Visibility.Collapsed : Visibility.Visible;
            RemoveTelemetry.Visibility = status.CanRemoveTelemetry || _removeBusy ? Visibility.Visible : Visibility.Collapsed;
            RemoveTelemetry.IsEnabled = !_removeBusy;
            ShowLine(status.Game, GameMark, GameGlyph, GameText);
            ShowLine(status.Stage, StageMark, StageGlyph, StageText);

            if (Address.Text != status.BrowserSourceAddress)
                Address.Text = status.BrowserSourceAddress;
            Picture.ShowAddress(status.TowerPictureAddress);
            TestTower.IsChecked = status.TestTowerShowing;
        }

        public void Close() => Picture.Close();

        private static string? ButtonText(StatusButton button)
        {
            switch (button)
            {
                case StatusButton.SwitchTelemetryOn:
                    return "Switch telemetry on";
                case StatusButton.MoveTelemetryToFreePort:
                    return "Move to a free port";
                case StatusButton.SignIn:
                    return "Sign in to RaceNet";
                default:
                    return null;
            }
        }

        private static void ShowLine(ReadyLine line, Ellipse mark, TextBlock glyph, TextBlock text)
        {
            ShowText(line, text);
            mark.SetResourceReference(Shape.FillProperty, StatusColors.Ready(line.Mark));
            glyph.SetResourceReference(TextBlock.ForegroundProperty, StatusColors.ReadyGlyph(line.Mark));
            glyph.Text = line.Mark == ReadyMark.Fine ? "✓" : line.Mark == ReadyMark.NeedsAttention ? "!" : "…";
        }

        /// <summary>
        /// Writes the line, with its name larger, bolder and in the full text colour. The account's name is what a
        /// Driver with two accounts looks for, and the small dim line around it hid it.
        /// </summary>
        private static void ShowText(ReadyLine line, TextBlock text)
        {
            // The status refreshes often, and new runs each time would end a selection or a screen reader's place.
            var shown = line.Text + "\n" + line.Name;
            if (Equals(text.Tag, shown))
                return;
            text.Tag = shown;
            var name = line.Name;
            if (name == null || name.Length == 0 || !line.Text.EndsWith(name, StringComparison.Ordinal))
            {
                text.Text = line.Text;
                return;
            }
            var strong = new Run(name) { FontSize = 13, FontWeight = FontWeights.SemiBold };
            strong.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
            text.Inlines.Clear();
            text.Inlines.Add(new Run(line.Text.Remove(line.Text.Length - name.Length)));
            text.Inlines.Add(strong);
        }

        private async void RowButton_Click(object sender, RoutedEventArgs e)
        {
            var context = _context;
            var button = _status?.Row.Button ?? StatusButton.None;
            if (context == null || _rowButtonBusy || button == StatusButton.None)
                return;
            _rowButtonBusy = true;
            RowButton.IsEnabled = false;
            try
            {
                switch (button)
                {
                    case StatusButton.SwitchTelemetryOn:
                        await context.Runner.SwitchTelemetryOn();
                        break;
                    case StatusButton.MoveTelemetryToFreePort:
                        await context.Runner.MoveTelemetryToFreePort();
                        break;
                    case StatusButton.SignIn:
                        await context.Runner.SignInAsync();
                        break;
                }
            }
            catch (Exception ex)
            {
                context.Log("Dashboard: " + button + " failed: " + ex);
            }
            finally
            {
                _rowButtonBusy = false;
                Refresh();
            }
        }

        private async void SignOut_Click(object sender, RoutedEventArgs e)
        {
            var context = _context;
            if (context == null || _signOutBusy)
                return;
            _signOutBusy = true;
            SignOut.IsEnabled = false;
            await Run(context, "signing out", () => context.Runner.SignOutAsync());
            _signOutBusy = false;
            Refresh();
        }

        private async void RemoveTelemetry_Click(object sender, RoutedEventArgs e)
        {
            var context = _context;
            if (context == null || _removeBusy)
                return;
            _removeBusy = true;
            RemoveTelemetry.IsEnabled = false;
            await Run(context, "removing telemetry", () => context.Runner.RemoveTelemetry());
            _removeBusy = false;
            Refresh();
        }

        // While the app does not serve the tower the runner changes nothing and says nothing, so each toggle shows the
        // status again at once rather than stay as clicked.
        private void TowerOn_Click(object sender, RoutedEventArgs e)
        {
            _context?.Runner.SetTowerOn(TowerOn.IsChecked == true);
            Refresh();
        }

        private void TestTower_Click(object sender, RoutedEventArgs e)
        {
            _context?.Runner.ShowTestTower(TestTower.IsChecked == true);
            Refresh();
        }

        private void CopyAddress_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(Address.Text);
            }
            catch (ExternalException ex)
            {
                // Another program holds the clipboard.
                _context?.Log("Dashboard: could not copy the address: " + ex.Message);
            }
        }

        private void UpdateLink_Click(object sender, RoutedEventArgs e)
        {
            var update = _status?.Update;
            if (update != null && _context != null)
                WindowsNotification.OpenPage(update.Page, _context.Log);
        }

        private static async Task Run(AppViewContext context, string what, Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception e)
            {
                context.Log("Dashboard: " + what + " failed: " + e);
            }
        }

        /// <summary>Shows the latest status again, so a finished action's button comes back at once.</summary>
        private void Refresh()
        {
            if (_context != null)
                Show(_context.Runner.Status);
        }
    }
}
