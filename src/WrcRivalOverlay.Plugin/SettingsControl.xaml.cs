using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.Plugin
{
    /// <summary>
    /// The plugin's screen in SimHub. It shows the host's settings and lines and hands every change straight to the
    /// <see cref="TowerCharge"/>, which applies and saves it while the plugin runs the tower. While the WRC rival tower
    /// app runs it instead, the screen shows the stand-down notice and greys out everything that would change the
    /// tower. Each take-back makes a new host, so the screen follows <see cref="TowerCharge.ChargeChanged"/>. Only
    /// Windows runs this, so it holds no logic worth testing.
    /// </summary>
    public partial class SettingsControl : UserControl
    {
        private static readonly (OverlayCorner Corner, string Name)[] Corners =
        {
            (OverlayCorner.TopRight, "Top right"),
            (OverlayCorner.TopLeft, "Top left"),
            (OverlayCorner.BottomRight, "Bottom right"),
            (OverlayCorner.BottomLeft, "Bottom left"),
        };

        private readonly TowerCharge _charge;
        private readonly SignInSession _signIn;
        private readonly UpdateChecker _updates;
        private readonly Action _openPreview;

        // The host this screen listens to: the one in charge, or null while the plugin does not run the tower.
        // Only touched on the UI thread.
        private OverlayHost? _host;

        // Between Loaded and Unloaded. Work posted to the dispatcher before Unloaded does nothing once it runs after,
        // so a closed screen never subscribes to a host again. Only touched on the UI thread.
        private bool _attached;
        private List<ClubChoice> _clubs = new List<ClubChoice>();
        private bool _showing;

        // WPF raises ValueChanged while InitializeComponent is still building the screen, for example when the Size
        // slider's Minimum lifts its value from 0 to 50. The handlers ignore everything until the constructor is done.
        private readonly bool _ready;

        public SettingsControl()
        {
            InitializeComponent();
            _charge = null!;
            _signIn = null!;
            _updates = null!;
            _openPreview = () => { };
        }

        /// <param name="version">The About section's line from <see cref="BuildVersion.Line"/>.</param>
        /// <param name="signIn">The plugin's sign-in, which outlives each host.</param>
        public SettingsControl(TowerCharge charge, SignInSession signIn, UpdateChecker updates, string version, string toggleActionName,
            Action openPreview) : this()
        {
            _charge = charge;
            _signIn = signIn;
            _updates = updates;
            _openPreview = openPreview;
            Version.Text = version;
            StandDownText.Text = TowerCharge.StandDownNotice;
            ToggleBinding.ActionName = toggleActionName;
            RivalsPerSide.ItemsSource = new[] { 1, 2, 3 };
            TowerOrder.ItemsSource = Orders;
            StandingsRows.ItemsSource = Enumerable.Range(Core.Tower.TowerSettings.MinStandingsRows,
                Core.Tower.TowerSettings.MaxStandingsRows - Core.Tower.TowerSettings.MinStandingsRows + 1).ToList();
            Corner.ItemsSource = Corners.Select(c => c.Name).ToList();
            // A screen reader hears the setting's name with each control, not a bare "Dry" or "Wet".
            AutomationProperties.SetName(PinnedClub, "Pinned club");
            SetChoiceName(Dry, "Time Trial surface", "Dry");
            SetChoiceName(Wet, "Time Trial surface", "Wet");
            SetChoiceName(Friends, "Time Trial rivals", "Friends");
            SetChoiceName(AllPlayers, "Time Trial rivals", "All players");
            foreach (var box in new[] { OffsetX, OffsetY, AheadColor, BehindColor, HighlightColor, Port })
            {
                box.LostKeyboardFocus += (s, e) => Commit((TextBox)s);
                box.KeyDown += (s, e) =>
                {
                    if (e.Key == Key.Enter)
                        Commit((TextBox)s);
                };
            }
            Loaded += (s, e) => Attach();
            _ready = true;
            Unloaded += (s, e) => Detach();
        }

        private void Attach()
        {
            // WPF can raise Loaded again without Unloaded in between.
            if (_attached)
                return;
            _attached = true;
            _charge.ChargeChanged += OnChargeChanged;
            _signIn.LineChanged += OnSignInLine;
            _updates.Found += OnUpdate;
            ShowUpdate(_updates.Available);
            FollowCharge();
        }

        private void Detach()
        {
            if (!_attached)
                return;
            _attached = false;
            _charge.ChargeChanged -= OnChargeChanged;
            _signIn.LineChanged -= OnSignInLine;
            _updates.Found -= OnUpdate;
            ListenTo(null);
        }

        // Comes from a timer thread or a thread pool thread.
        private void OnChargeChanged() => OnUiThread(FollowCharge);

        /// <summary>Runs <paramref name="show"/> on the UI thread, unless the screen has been unloaded by then.</summary>
        private void OnUiThread(Action show) => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_attached)
                show();
        }));

        /// <summary>
        /// Listens to the host in charge, or to none while standing down, and shows everything again from it: the
        /// settings and the sign-in may have changed while the app had the tower.
        /// </summary>
        private void FollowCharge()
        {
            var host = _charge.InCharge ? _charge.CurrentHost : null;
            ListenTo(host);
            StandDownBanner.Visibility = _charge.StoodDown ? Visibility.Visible : Visibility.Collapsed;
            // Everything that changes the tower is greyed out unless this plugin runs it.
            SettingsPanel.IsEnabled = host != null;
            ShowStatus();
            ShowSignIn(_signIn.Line);
            Show(_charge.Settings);
        }

        private void ListenTo(OverlayHost? host)
        {
            if (ReferenceEquals(host, _host))
                return;
            if (_host != null)
            {
                _host.StatusLineChanged -= OnStatusLine;
                _host.SettingsChanged -= OnSettings;
                _host.TestTowerChanged -= OnTestTower;
            }
            _host = host;
            if (host != null)
            {
                host.StatusLineChanged += OnStatusLine;
                host.SettingsChanged += OnSettings;
                host.TestTowerChanged += OnTestTower;
            }
        }

        private void OnUpdate(PluginRelease release) => OnUiThread(() => ShowUpdate(release));

        /// <summary>The banner at the top, shown only while a newer release is out.</summary>
        private void ShowUpdate(PluginRelease? release)
        {
            if (release == null)
            {
                UpdateBanner.Visibility = Visibility.Collapsed;
                return;
            }
            UpdateText.Text = $"Version {release.Tag} is out. ";
            UpdateLink.NavigateUri = release.Page;
            UpdateLink.ToolTip = release.Page.AbsoluteUri;
            UpdateBanner.Visibility = Visibility.Visible;
        }

        // Host events come from any thread. Each handler shows what is current once it runs on the UI thread, so a late
        // event from a host that has since stood down shows nothing stale.
        private void OnStatusLine(string line) => OnUiThread(ShowStatus);

        private static readonly Color Good = Color.FromRgb(0x3d, 0xdc, 0x84);
        private static readonly Color Warning = Color.FromRgb(0xff, 0xb3, 0x00);
        private static readonly Color Neutral = Color.FromRgb(0x80, 0x80, 0x80);

        /// <summary>The host's status line, or the stand-down line while the app runs the tower.</summary>
        private void ShowStatus()
        {
            var host = _host;
            if (host == null)
            {
                StatusLine.Text = _charge.StoodDown ? TowerCharge.StandDownStatusLine : "";
                Tint(StatusBanner, Neutral);
                return;
            }
            StatusLine.Text = host.StatusLine;
            Tint(StatusBanner, host.StatusTone switch
            {
                StatusTone.Live => Good,
                StatusTone.Problem => Warning,
                _ => Neutral,
            });
        }

        private static void Tint(Border banner, Color color)
        {
            banner.BorderBrush = new SolidColorBrush(color);
            banner.Background = new SolidColorBrush(Color.FromArgb(0x26, color.R, color.G, color.B));
        }

        private void OnSignInLine(string line) => OnUiThread(() => ShowSignIn(_signIn.Line));

        /// <summary>The sign-in line, and the buttons that make sense for where the sign-in stands.</summary>
        private void ShowSignIn(string line)
        {
            var phase = _signIn.Phase;
            SignInLine.Text = phase == SignInPhase.SignedIn ? "\u2714  " + line : line;
            Tint(SignInBanner, phase switch
            {
                SignInPhase.SignedIn => Good,
                SignInPhase.Retrying or SignInPhase.NeedsSignIn => Warning,
                _ => Neutral,
            });

            // Only the button that fits shows: Sign out while signed in, Sign in to RaceNet while signed out.
            SignInButton.Visibility = phase == SignInPhase.SignedIn ? Visibility.Collapsed : Visibility.Visible;
            SignOutButton.Visibility = phase == SignInPhase.SignedOut ? Visibility.Collapsed : Visibility.Visible;
            SignOutButton.Margin = SignInButton.Visibility == Visibility.Visible ? new Thickness(8, 0, 0, 0) : new Thickness(0);
            // Both are off while the app has the sign-in.
            SignInButton.IsEnabled = _charge.CanSignIn;
            SignOutButton.IsEnabled = _charge.CanSignOut;
        }

        private void OnSettings(PluginSettings settings) => OnUiThread(() => Show(_charge.Settings));

        private void OnTestTower(bool on) => OnUiThread(() => ShowTestTower.IsChecked = _host?.ShowTestTower == true);

        /// <summary>Puts the settings on screen without treating that as the Driver changing them.</summary>
        private void Show(PluginSettings s)
        {
            _showing = true;
            try
            {
                TowerOn.IsChecked = s.TowerOn;
                RivalsPerSide.SelectedItem = s.RivalsPerSide;
                TowerOrder.SelectedIndex = s.TowerOrder == Core.Gaps.TowerOrder.StageTime ? 1 : 0;
                ShowClubs(s);
                TimeTrialOn.IsChecked = s.TimeTrialOn;
                Dry.IsChecked = !s.TimeTrialWet;
                Wet.IsChecked = s.TimeTrialWet;
                var everyone = s.TimeTrialBoard == Core.Tower.TimeTrialBoard.Everyone;
                Friends.IsChecked = !everyone;
                AllPlayers.IsChecked = everyone;
                // With the Time Trial tower off the tower never reads a Time Trial board, so the question is moot.
                TimeTrialCard.Visibility = s.TimeTrialOn ? Visibility.Visible : Visibility.Collapsed;
                Grid.SetColumnSpan(ClubCard, s.TimeTrialOn ? 1 : 3);
                ResultHold.Value = s.ResultHoldSeconds;
                ResultHoldText.Text = s.ResultHoldSeconds + " s";
                AlwaysShow.IsChecked = s.AlwaysShow;
                StandingsOn.IsChecked = s.StandingsOn;
                StandingsRows.SelectedItem = s.StandingsRows;
                ShowTestTower.IsChecked = _host?.ShowTestTower == true;
                Corner.SelectedIndex = Array.FindIndex(Corners, c => c.Corner == s.Corner);
                OffsetX.Text = s.OffsetX.ToString(CultureInfo.InvariantCulture);
                OffsetY.Text = s.OffsetY.ToString(CultureInfo.InvariantCulture);
                Size.Value = s.SizePercent;
                SizeText.Text = s.SizePercent + "%";
                ShowColor(AheadColor, AheadSwatch, s.AheadColor);
                ShowColor(BehindColor, BehindSwatch, s.BehindColor);
                ShowColor(HighlightColor, HighlightSwatch, s.HighlightColor);
                PanelOpacity.Value = s.PanelOpacityPercent;
                PanelOpacityText.Text = s.PanelOpacityPercent + "%";
                foreach (var (slider, text, get, _) in TextSizes())
                {
                    slider.Value = get(s);
                    text.Text = get(s) + "%";
                }
                Port.Text = s.Port.ToString(CultureInfo.InvariantCulture);
                Address.Text = _charge.BrowserSourceAddress;
                SaveRaceNetData.IsChecked = s.SaveRaceNetData;
            }
            finally
            {
                _showing = false;
            }
        }

        private static void ShowColor(TextBox box, Border swatch, string color)
        {
            box.Text = color;
            swatch.Background = (Brush)new BrushConverter().ConvertFromInvariantString(color)!;
        }

        private void ShowClubs(PluginSettings s)
        {
            var choices = new List<ClubChoice> { new ClubChoice(null, "Any of my clubs") };
            choices.AddRange(_clubs);
            if (s.PinnedClubId != null && choices.All(c => c.Id != s.PinnedClubId))
                choices.Add(new ClubChoice(s.PinnedClubId, s.PinnedClubName ?? "Club " + s.PinnedClubId));
            PinnedClub.ItemsSource = choices;
            PinnedClub.SelectedItem = choices.First(c => c.Id == s.PinnedClubId);
        }

        private void Change(Action<PluginSettings> change)
        {
            if (!_showing)
                _charge.ChangeSettings(change);
        }

        /// <summary>A text box takes effect on Enter or when it loses focus. A value that does not read goes back to the current one.</summary>
        private void Commit(TextBox box)
        {
            if (_showing)
                return;
            var text = box.Text.Trim();
            var isNumber = int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number);
            if (box == OffsetX && isNumber)
                Change(s => s.OffsetX = number);
            else if (box == OffsetY && isNumber)
                Change(s => s.OffsetY = number);
            else if (box == Port && isNumber)
                Change(s => s.Port = number);
            else if (box == AheadColor && PluginSettings.IsColor(text))
                Change(s => s.AheadColor = text);
            else if (box == BehindColor && PluginSettings.IsColor(text))
                Change(s => s.BehindColor = text);
            else if (box == HighlightColor && PluginSettings.IsColor(text))
                Change(s => s.HighlightColor = text);
            // Shows the value as the host clamped it, or the old one if this one did not read.
            Show(_charge.Settings);
        }

        private void TowerOn_Click(object sender, RoutedEventArgs e) => Change(s => s.TowerOn = TowerOn.IsChecked == true);

        private void RivalsPerSide_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready)
                return;
            if (RivalsPerSide.SelectedItem is int count)
                Change(s => s.RivalsPerSide = count);
        }

        private static readonly string[] Orders = { "Rally time", "Stage time" };

        private void TowerOrder_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready || TowerOrder.SelectedIndex < 0)
                return;
            var order = TowerOrder.SelectedIndex == 1 ? Core.Gaps.TowerOrder.StageTime : Core.Gaps.TowerOrder.RallyTime;
            Change(s => s.TowerOrder = order);
        }

        private static void SetChoiceName(DependencyObject control, string setting, string choice) =>
            AutomationProperties.SetName(control, setting + ", " + choice);

        private void TimeTrialOn_Click(object sender, RoutedEventArgs e) => Change(s => s.TimeTrialOn = TimeTrialOn.IsChecked == true);

        private void TimeTrialSurface_Click(object sender, RoutedEventArgs e)
        {
            var wet = Wet.IsChecked == true;
            Change(s => s.TimeTrialWet = wet);
        }

        private void TimeTrialBoard_Click(object sender, RoutedEventArgs e)
        {
            var board = AllPlayers.IsChecked == true ? Core.Tower.TimeTrialBoard.Everyone : Core.Tower.TimeTrialBoard.Friends;
            Change(s => s.TimeTrialBoard = board);
        }

        private void PinnedClub_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready)
                return;
            if (PinnedClub.SelectedItem is ClubChoice club)
                Change(s =>
                {
                    s.PinnedClubId = club.Id;
                    s.PinnedClubName = club.Id == null ? null : club.Name;
                });
        }

        private async void LoadClubs_Click(object sender, RoutedEventArgs e)
        {
            var host = _host;
            if (host == null)
                return;
            LoadClubs.IsEnabled = false;
            ShowClubsLine("Asking RaceNet for your clubs.");
            try
            {
                var result = await host.LoadClubsAsync();
                if (result.IsSuccess && result.Value != null)
                {
                    _clubs = result.Value.Select(c => new ClubChoice(c.ClubId, c.IsActiveNow ? c.ClubName : c.ClubName + ", no championship running")).ToList();
                    ShowClubsLine(_clubs.Count == 0 ? "RaceNet lists no active clubs for this account." : "");
                }
                else
                {
                    ShowClubsLine(SettingsTexts.ClubsFailed(result.Error));
                }
                Show(_charge.Settings);
            }
            catch (Exception ex)
            {
                ShowClubsLine(SettingsTexts.ClubsFailed(ex.Message));
            }
            finally
            {
                LoadClubs.IsEnabled = true;
            }
        }

        private void ShowClubsLine(string text)
        {
            ClubsLine.Text = text;
            ClubsLine.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void AlwaysShow_Click(object sender, RoutedEventArgs e) => Change(s => s.AlwaysShow = AlwaysShow.IsChecked == true);

        private void StandingsOn_Click(object sender, RoutedEventArgs e) => Change(s => s.StandingsOn = StandingsOn.IsChecked == true);

        private void StandingsRows_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready)
                return;
            if (StandingsRows.SelectedItem is int rows)
                Change(s => s.StandingsRows = rows);
        }

        private void ResultHold_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_ready)
                return;
            var seconds = (int)Math.Round(e.NewValue);
            ResultHoldText.Text = seconds + " s";
            Change(s => s.ResultHoldSeconds = seconds);
        }

        private void SaveRaceNetData_Click(object sender, RoutedEventArgs e) => Change(s => s.SaveRaceNetData = SaveRaceNetData.IsChecked == true);

        /// <summary>Opens the folder the RaceNet data is saved in, made first if nothing has been saved yet.</summary>
        private void OpenSavesFolder_Click(object sender, RoutedEventArgs e)
        {
            var folder = _host?.SavesFolder;
            if (folder == null)
                return;
            try
            {
                System.IO.Directory.CreateDirectory(folder);
                using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true }))
                {
                }
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException
                || ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
            {
                // Nothing to show it in. The folder is %LOCALAPPDATA%\WrcRivalOverlay\racenet-saves.
            }
        }

        /// <summary>Opens a link in the Driver's own browser.</summary>
        private void Link_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
        {
            e.Handled = true;
            try
            {
                using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }))
                {
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
            {
                // No browser is set up to open it. The link's tooltip shows the address to type in by hand.
            }
        }

        private void Preview_Click(object sender, RoutedEventArgs e) => _openPreview();

        private void ShowTestTower_Click(object sender, RoutedEventArgs e)
        {
            var host = _host;
            if (host != null)
                host.ShowTestTower = ShowTestTower.IsChecked == true;
            else
                ShowTestTower.IsChecked = false;
        }

        private void Corner_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready)
                return;
            if (Corner.SelectedIndex >= 0)
            {
                var corner = Corners[Corner.SelectedIndex].Corner;
                Change(s => s.Corner = corner);
            }
        }

        private void Size_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_ready)
                return;
            var percent = (int)Math.Round(e.NewValue);
            SizeText.Text = percent + "%";
            Change(s => s.SizePercent = percent);
        }

        private void PanelOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_ready)
                return;
            var percent = (int)Math.Round(e.NewValue);
            PanelOpacityText.Text = percent + "%";
            Change(s => s.PanelOpacityPercent = percent);
        }

        /// <summary>The six text size sliders, each with its label and the setting it reads and writes.</summary>
        private (Slider Slider, TextBlock Text, Func<PluginSettings, int> Get, Action<PluginSettings, int> Set)[] TextSizes() => new (Slider, TextBlock, Func<PluginSettings, int>, Action<PluginSettings, int>)[]
        {
            (TitleSize, TitleSizeText, s => s.TitleSizePercent, (s, v) => s.TitleSizePercent = v),
            (HeadingsSize, HeadingsSizeText, s => s.HeadingsSizePercent, (s, v) => s.HeadingsSizePercent = v),
            (NamesSize, NamesSizeText, s => s.NamesSizePercent, (s, v) => s.NamesSizePercent = v),
            (PositionsSize, PositionsSizeText, s => s.PositionsSizePercent, (s, v) => s.PositionsSizePercent = v),
            (TimesSize, TimesSizeText, s => s.TimesSizePercent, (s, v) => s.TimesSizePercent = v),
            (BottomLineSize, BottomLineSizeText, s => s.BottomLineSizePercent, (s, v) => s.BottomLineSizePercent = v),
        };

        private void TextSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_ready)
                return;
            var percent = (int)Math.Round(e.NewValue);
            foreach (var (slider, text, _, set) in TextSizes())
            {
                if (slider != sender)
                    continue;
                text.Text = percent + "%";
                Change(s => set(s, percent));
            }
        }

        private void ResetAppearance_Click(object sender, RoutedEventArgs e) => _charge.ResetAppearance();

        private void CopyAddress_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(_charge.BrowserSourceAddress);
            }
            catch (Exception)
            {
                // Another program can hold the clipboard. The address is in the box to copy by hand.
            }
        }

        private async void SignIn_Click(object sender, RoutedEventArgs e) => await RunSignIn(() => _charge.SignInWithWindowAsync());

        private async void SignOut_Click(object sender, RoutedEventArgs e) => await RunSignIn(() => _charge.SignOutAsync());

        /// <summary>Runs a sign-in button's work with the buttons off, and shows the line it ends with.</summary>
        private async System.Threading.Tasks.Task RunSignIn(Func<System.Threading.Tasks.Task<string>> work)
        {
            SignInButton.IsEnabled = SignOutButton.IsEnabled = false;
            string line;
            try
            {
                line = await work();
            }
            catch (Exception ex)
            {
                line = "Sign-in failed: " + ex.GetType().Name + ".";
            }
            ShowSignIn(line);
        }

        private sealed class ClubChoice
        {
            public ClubChoice(string? id, string name)
            {
                Id = id;
                Name = name;
            }

            public string? Id { get; }

            public string Name { get; }

            public override string ToString() => Name;
        }
    }
}
