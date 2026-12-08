using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Core.Tower;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.App.Views
{
    /// <summary>
    /// The Tower tab: which rivals the tower shows and how, the Time Trial settings, and what shows after the finish.
    /// It shows the settings from each <see cref="AppStatus"/> and hands every change to the runner, as the plugin's
    /// screen hands it to its host. Log lines start with <c>Tower tab: </c>.
    /// </summary>
    internal sealed partial class TowerView : UserControl, IAppView
    {
        private static readonly string[] Orders = { SettingsTexts.RallyTime, SettingsTexts.StageTime };

        private static readonly string[] Surfaces = { SettingsTexts.Dry, SettingsTexts.Wet };

        private static readonly string[] Boards = { SettingsTexts.Friends, SettingsTexts.AllPlayers };

        private AppViewContext? _context;

        // The clubs "Load my clubs" found, kept until the app exits.
        private List<ClubChoice> _clubs = new List<ClubChoice>();

        // The pinned club list on screen, so it is made again only when it changes and an open list stays open.
        private string _clubsShown = "";
        private bool _loadingClubs;

        // While Show puts the settings on screen. The controls' change events then do not hand anything to the runner,
        // so a change made elsewhere is never written back.
        private bool _showing;

        // WPF raises the change events while InitializeComponent builds the tab. They are ignored until it is done.
        private readonly bool _ready;

        public TowerView()
        {
            InitializeComponent();
            RivalsPerSide.ItemsSource = new[] { 1, 2, 3 };
            TowerOrder.ItemsSource = Orders;
            TimeTrialSurface.ItemsSource = Surfaces;
            TimeTrialBoard.ItemsSource = Boards;
            StandingsRows.ItemsSource = Enumerable.Range(TowerSettings.MinStandingsRows,
                TowerSettings.MaxStandingsRows - TowerSettings.MinStandingsRows + 1).ToList();
            _ready = true;
        }

        public void Attach(AppViewContext context)
        {
            _context = context;
        }

        public void Close()
        {
            // Nothing runs on its own here.
        }

        public void Show(AppStatus status)
        {
            var s = status.Settings;
            _showing = true;
            try
            {
                RivalsPerSide.SelectedItem = s.RivalsPerSide;
                TowerOrder.SelectedIndex = s.TowerOrder == Core.Gaps.TowerOrder.StageTime ? 1 : 0;
                ShowClubs(s);
                TestTower.IsChecked = status.TestTowerShowing;
                TimeTrialOn.IsChecked = s.TimeTrialOn;
                TimeTrialSurface.SelectedIndex = s.TimeTrialWet ? 1 : 0;
                TimeTrialBoard.SelectedIndex = s.TimeTrialBoard == Core.Tower.TimeTrialBoard.Everyone ? 1 : 0;
                ResultHold.Value = s.ResultHoldSeconds;
                ResultHoldText.Text = s.ResultHoldSeconds + " s";
                AlwaysShow.IsChecked = s.AlwaysShow;
                StandingsOn.IsChecked = s.StandingsOn;
                StandingsRows.SelectedItem = s.StandingsRows;
            }
            finally
            {
                _showing = false;
            }
        }

        /// <summary>None, the loaded clubs, and the pinned club when it is not among them, as the plugin lists them.</summary>
        private void ShowClubs(PluginSettings s)
        {
            var choices = new List<ClubChoice> { new ClubChoice(null, SettingsTexts.NoPinnedClub) };
            choices.AddRange(_clubs);
            if (s.PinnedClubId != null && choices.All(c => c.Id != s.PinnedClubId))
                choices.Add(new ClubChoice(s.PinnedClubId, s.PinnedClubName ?? "Club " + s.PinnedClubId));
            var shown = string.Join("\n", choices.Select(c => c.Id + "\t" + c.Name));
            if (shown != _clubsShown)
            {
                _clubsShown = shown;
                PinnedClub.ItemsSource = choices;
            }
            var list = (IEnumerable<ClubChoice>)PinnedClub.ItemsSource;
            var selected = list.First(c => c.Id == s.PinnedClubId);
            if (!ReferenceEquals(PinnedClub.SelectedItem, selected))
                PinnedClub.SelectedItem = selected;
        }

        /// <summary>
        /// Hands the change to the runner, then shows the settings again. While another program holds the web port the
        /// runner takes only a new port, so a list, slider or toggle it refused goes back at once.
        /// </summary>
        private void Change(Action<PluginSettings> change)
        {
            if (!_ready || _showing)
                return;
            _context?.Runner.ChangeSettings(change);
            Refresh();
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

        private void PinnedClub_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PinnedClub.SelectedItem is ClubChoice club)
                Change(s =>
                {
                    s.PinnedClubId = club.Id;
                    s.PinnedClubName = club.Id == null ? null : club.Name;
                });
        }

        private async void LoadClubs_Click(object sender, RoutedEventArgs e)
        {
            var context = _context;
            if (context == null || _loadingClubs)
                return;
            _loadingClubs = true;
            LoadClubs.IsEnabled = false;
            ShowClubsLine(SettingsTexts.AskingForClubs);
            try
            {
                var result = await context.Runner.LoadClubsAsync();
                if (result.IsSuccess && result.Value != null)
                {
                    _clubs = result.Value
                        .Select(c => new ClubChoice(c.ClubId, c.IsActiveNow ? c.ClubName : c.ClubName + SettingsTexts.NoChampionshipSuffix))
                        .ToList();
                    ShowClubsLine(_clubs.Count == 0 ? SettingsTexts.NoActiveClubs : "");
                }
                else
                {
                    ShowClubsLine(SettingsTexts.ClubsFailed(result.Error));
                }
            }
            catch (Exception ex)
            {
                context.Log("Tower tab: loading the clubs failed: " + ex);
                ShowClubsLine(SettingsTexts.ClubsFailed(ex.Message));
            }
            finally
            {
                _loadingClubs = false;
                LoadClubs.IsEnabled = true;
                Refresh();
            }
        }

        private void ShowClubsLine(string text)
        {
            ClubsLine.Text = text;
            ClubsLine.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        // While the app does not serve the tower the runner changes nothing and says nothing, so the toggle shows the
        // status again at once rather than stay as clicked, as the Dashboard's toggles do.
        private void TestTower_Click(object sender, RoutedEventArgs e)
        {
            _context?.Runner.ShowTestTower(TestTower.IsChecked == true);
            Refresh();
        }

        private void TimeTrialOn_Click(object sender, RoutedEventArgs e)
        {
            Change(s => s.TimeTrialOn = TimeTrialOn.IsChecked == true);
        }

        private void TimeTrialSurface_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TimeTrialSurface.SelectedIndex < 0)
                return;
            var wet = TimeTrialSurface.SelectedIndex == 1;
            Change(s => s.TimeTrialWet = wet);
        }

        private void TimeTrialBoard_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TimeTrialBoard.SelectedIndex < 0)
                return;
            var board = TimeTrialBoard.SelectedIndex == 1 ? Core.Tower.TimeTrialBoard.Everyone : Core.Tower.TimeTrialBoard.Friends;
            Change(s => s.TimeTrialBoard = board);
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

        /// <summary>Shows the latest status again, so a control the runner did not act on goes back at once.</summary>
        private void Refresh()
        {
            if (_context != null)
                Show(_context.Runner.Status);
        }

        private void StandingsRows_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (StandingsRows.SelectedItem is int rows)
                Change(s => s.StandingsRows = rows);
        }

        /// <summary>One line of the pinned club list. The list shows <see cref="Name"/>.</summary>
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
