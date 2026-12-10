using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.Tower;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.App.Views
{
    /// <summary>
    /// The Appearance tab: what the tower shows and how it looks. First how many rivals and in which order, and what
    /// shows after the finish. Then where the tower sits and how big, its colours, and its text sizes. An actual-size
    /// picture of the local test preview follows every change, and the buttons under it choose which moment of the
    /// stage it shows, or the rally standings. Each change goes to the
    /// runner at once, as the plugin's sliders do, so the picture and the browser source follow a slider as it moves.
    /// Log lines start with <c>Appearance tab: </c>.
    /// </summary>
    internal sealed partial class AppearanceView : UserControl, IAppView
    {
        private static readonly (OverlayCorner Corner, string Name)[] Corners =
        {
            (OverlayCorner.TopRight, SettingsTexts.TopRight),
            (OverlayCorner.TopLeft, SettingsTexts.TopLeft),
            (OverlayCorner.BottomRight, SettingsTexts.BottomRight),
            (OverlayCorner.BottomLeft, SettingsTexts.BottomLeft),
        };

        private static readonly string[] Orders = { SettingsTexts.RallyTime, SettingsTexts.StageTime };

        private AppViewContext? _context;

        // While Show puts the settings on screen. The controls' change events then do not hand anything to the runner,
        // so a change made elsewhere is never written back.
        private bool _showing;

        // WPF raises ValueChanged while InitializeComponent builds the tab, for example when a slider's Minimum lifts
        // its value from 0 to 50. The handlers ignore everything until the constructor is done.
        private readonly bool _ready;

        public AppearanceView()
        {
            InitializeComponent();
            RivalsPerSide.ItemsSource = new[] { 1, 2, 3 };
            TowerOrder.ItemsSource = Orders;
            StandingsRows.ItemsSource = Enumerable.Range(TowerSettings.MinStandingsRows,
                TowerSettings.MaxStandingsRows - TowerSettings.MinStandingsRows + 1).ToList();
            Corner.ItemsSource = Corners.Select(c => c.Name).ToList();
            foreach (var step in Steps.Children.OfType<RadioButton>())
                AutomationProperties.SetName(step, "Picture shows " + step.Content);
            foreach (var box in TextBoxes())
            {
                box.TextChanged += (s, e) => Typed((TextBox)s);
                box.LostKeyboardFocus += (s, e) => Done();
                box.KeyDown += (s, e) =>
                {
                    if (e.Key == Key.Enter)
                        Done();
                };
            }
            _ready = true;
        }

        public void Attach(AppViewContext context)
        {
            _context = context;
            Picture.ScaleChanged += scale => ScaleLine.Text = PictureScale.Line(scale);
            Picture.Use(context.PreviewBrowser, context.Log);
        }

        public void Show(AppStatus status) => Show(status, false);

        public void Close() => Picture.Close();

        /// <param name="evenWhileTyping">
        /// Also puts the value in the text box that has the keyboard. Otherwise that box keeps what is typed in it until
        /// Enter or until it loses the keyboard, so a number cut short or a colour half typed stays as it is.
        /// </param>
        private void Show(AppStatus status, bool evenWhileTyping)
        {
            var s = status.Settings;
            _showing = true;
            try
            {
                RivalsPerSide.SelectedItem = s.RivalsPerSide;
                TowerOrder.SelectedIndex = s.TowerOrder == Core.Gaps.TowerOrder.StageTime ? 1 : 0;
                ResultHold.Value = s.ResultHoldSeconds;
                ResultHoldText.Text = s.ResultHoldSeconds + " s";
                AlwaysShow.IsChecked = s.AlwaysShow;
                StandingsOn.IsChecked = s.StandingsOn;
                StandingsRows.SelectedItem = s.StandingsRows;
                Corner.SelectedIndex = Array.FindIndex(Corners, c => c.Corner == s.Corner);
                ShowText(OffsetX, s.OffsetX.ToString(CultureInfo.InvariantCulture), evenWhileTyping);
                ShowText(OffsetY, s.OffsetY.ToString(CultureInfo.InvariantCulture), evenWhileTyping);
                ShowColor(AheadColor, AheadSwatch, s.AheadColor, evenWhileTyping);
                ShowColor(BehindColor, BehindSwatch, s.BehindColor, evenWhileTyping);
                ShowColor(HighlightColor, HighlightSwatch, s.HighlightColor, evenWhileTyping);
                foreach (var (slider, text, get, _) in Percents())
                {
                    slider.Value = get(s);
                    text.Text = get(s) + "%";
                }
            }
            finally
            {
                _showing = false;
            }
            foreach (var step in Steps.Children.OfType<RadioButton>())
                step.IsChecked = StepOf(step) == status.TestPreviewStep;
            Picture.ShowAddress(status.TestPreviewAddress);
        }

        // Each button's Tag is its step, as XAML wrote it.
        private static int StepOf(RadioButton step) => int.Parse((string)step.Tag, CultureInfo.InvariantCulture);

        private void Step_Click(object sender, RoutedEventArgs e) => _context?.Runner.ShowPreviewStep(StepOf((RadioButton)sender));

        private static void ShowText(TextBox box, string text, bool evenWhileTyping)
        {
            if (box.Text != text && (evenWhileTyping || !box.IsKeyboardFocusWithin))
                box.Text = text;
        }

        private static void ShowColor(TextBox box, Border swatch, string color, bool evenWhileTyping)
        {
            ShowText(box, color, evenWhileTyping);
            // The settings hold only colours that read, so the converter never fails here.
            if (!(swatch.Tag is string shown) || shown != color)
            {
                swatch.Background = (Brush)new BrushConverter().ConvertFromInvariantString(color)!;
                swatch.Tag = color;
            }
        }

        private TextBox[] TextBoxes() => new[] { OffsetX, OffsetY, AheadColor, BehindColor, HighlightColor };

        /// <summary>The sliders, each with its value text and the setting it reads and writes.</summary>
        private (Slider Slider, TextBlock Text, Func<PluginSettings, int> Get, Action<PluginSettings, int> Set)[] Percents() =>
            new (Slider, TextBlock, Func<PluginSettings, int>, Action<PluginSettings, int>)[]
            {
                (Size, SizeText, s => s.SizePercent, (s, v) => s.SizePercent = v),
                (PanelOpacity, PanelOpacityText, s => s.PanelOpacityPercent, (s, v) => s.PanelOpacityPercent = v),
                (TitleSize, TitleSizeText, s => s.TitleSizePercent, (s, v) => s.TitleSizePercent = v),
                (HeadingsSize, HeadingsSizeText, s => s.HeadingsSizePercent, (s, v) => s.HeadingsSizePercent = v),
                (NamesSize, NamesSizeText, s => s.NamesSizePercent, (s, v) => s.NamesSizePercent = v),
                (PositionsSize, PositionsSizeText, s => s.PositionsSizePercent, (s, v) => s.PositionsSizePercent = v),
                (TimesSize, TimesSizeText, s => s.TimesSizePercent, (s, v) => s.TimesSizePercent = v),
                (BottomLineSize, BottomLineSizeText, s => s.BottomLineSizePercent, (s, v) => s.BottomLineSizePercent = v),
            };

        /// <summary>
        /// Hands the change to the runner, then shows the settings again. While another program holds the web port the
        /// runner takes no appearance change, so a list or slider goes back at once. A box being typed in keeps its text
        /// until Enter or until it loses the keyboard, as always.
        /// </summary>
        private void Change(Action<PluginSettings> change)
        {
            if (!_ready || _showing || _context == null)
                return;
            _context.Runner.ChangeSettings(change);
            Show(_context.Runner.Status, false);
        }

        private void RivalsPerSide_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (RivalsPerSide.SelectedItem is int count)
                Change(s => s.RivalsPerSide = count);
        }

        private void TowerOrder_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TowerOrder.SelectedIndex < 0)
                return;
            var order = TowerOrder.SelectedIndex == 1 ? Core.Gaps.TowerOrder.StageTime : Core.Gaps.TowerOrder.RallyTime;
            Change(s => s.TowerOrder = order);
        }

        private void ResultHold_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_ready)
                return;
            var seconds = (int)Math.Round(e.NewValue);
            ResultHoldText.Text = seconds + " s";
            Change(s => s.ResultHoldSeconds = seconds);
        }

        private void AlwaysShow_Click(object sender, RoutedEventArgs e)
        {
            Change(s => s.AlwaysShow = AlwaysShow.IsChecked == true);
        }

        private void StandingsOn_Click(object sender, RoutedEventArgs e)
        {
            Change(s => s.StandingsOn = StandingsOn.IsChecked == true);
        }

        private void StandingsRows_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (StandingsRows.SelectedItem is int rows)
                Change(s => s.StandingsRows = rows);
        }

        private void Corner_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready || Corner.SelectedIndex < 0)
                return;
            var corner = Corners[Corner.SelectedIndex].Corner;
            Change(s => s.Corner = corner);
        }

        private void Percent_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_ready)
                return;
            var percent = (int)Math.Round(e.NewValue);
            foreach (var (slider, text, _, set) in Percents())
            {
                if (!ReferenceEquals(slider, sender))
                    continue;
                text.Text = percent + "%";
                Change(s => set(s, percent));
            }
        }

        /// <summary>
        /// Each key typed in a box: a whole number or a <c>#rgb</c> or <c>#rrggbb</c> colour applies at once, so the
        /// picture follows. Anything else changes nothing until it reads.
        /// </summary>
        private void Typed(TextBox box)
        {
            if (!_ready || _showing)
                return;
            var text = box.Text.Trim();
            var isNumber = int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number);
            if (ReferenceEquals(box, OffsetX) && isNumber)
                Change(s => s.OffsetX = number);
            else if (ReferenceEquals(box, OffsetY) && isNumber)
                Change(s => s.OffsetY = number);
            else if (ReferenceEquals(box, AheadColor) && PluginSettings.IsColor(text))
                Change(s => s.AheadColor = text);
            else if (ReferenceEquals(box, BehindColor) && PluginSettings.IsColor(text))
                Change(s => s.BehindColor = text);
            else if (ReferenceEquals(box, HighlightColor) && PluginSettings.IsColor(text))
                Change(s => s.HighlightColor = text);
        }

        /// <summary>Enter, or a box losing the keyboard: shows the value as it was saved, or the old one if the text never read.</summary>
        private void Done()
        {
            if (_ready && _context != null)
                Show(_context.Runner.Status, true);
        }

        private void Reset_Click(object sender, RoutedEventArgs e) => _context?.Runner.ResetAppearance();
    }
}
