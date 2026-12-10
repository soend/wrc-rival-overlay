using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Core.Tower;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.App.Views
{
    /// <summary>
    /// The Dashboard's two cards for the choices that decide which board the tower reads. "Driving a club rally?" holds
    /// the pinned club with Load my clubs, and "Driving a Time Trial?" holds the surface and the rivals. The game tells
    /// the app none of them, so they sit on the first tab, straight under the status row, each under the question that
    /// says when it matters. It shows the settings from each <see cref="AppStatus"/> and hands every change to the runner.
    /// Log lines start with <c>Dashboard: </c>.
    /// </summary>
    internal sealed partial class BoardChoices : UserControl
    {
        private AppViewContext? _context;

        // The clubs "Load my clubs" found, kept until the app exits.
        private List<ClubChoice> _clubs = new List<ClubChoice>();

        // The pinned club list on screen, so it is made again only when it changes and an open list stays open.
        private string _clubsShown = "";
        private bool _loadingClubs;

        // While Show puts the settings on screen. The list's change event then hands nothing to the runner, so a change
        // made elsewhere is never written back.
        private bool _showing;

        // WPF raises the change events while InitializeComponent builds the card. They are ignored until it is done.
        private readonly bool _ready;

        public BoardChoices()
        {
            InitializeComponent();
            // A screen reader hears the setting's name with each button, not a bare "Dry" or "Wet".
            AutomationProperties.SetName(Dry, SettingsTexts.TimeTrialSurface + ", " + SettingsTexts.Dry);
            AutomationProperties.SetName(Wet, SettingsTexts.TimeTrialSurface + ", " + SettingsTexts.Wet);
            AutomationProperties.SetName(Friends, SettingsTexts.TimeTrialRivals + ", " + SettingsTexts.Friends);
            AutomationProperties.SetName(AllPlayers, SettingsTexts.TimeTrialRivals + ", " + SettingsTexts.AllPlayers);
            _ready = true;
        }

        public void Attach(AppViewContext context)
        {
            _context = context;
        }

        public void Show(AppStatus status)
        {
            var s = status.Settings;
            _showing = true;
            try
            {
                ShowClubs(s);
                Dry.IsChecked = !s.TimeTrialWet;
                Wet.IsChecked = s.TimeTrialWet;
                var everyone = s.TimeTrialBoard == TimeTrialBoard.Everyone;
                Friends.IsChecked = !everyone;
                AllPlayers.IsChecked = everyone;
                // With the Time Trial tower off the tower never reads a Time Trial board, so the question is moot.
                TimeTrialCard.Visibility = s.TimeTrialOn ? Visibility.Visible : Visibility.Collapsed;
                Grid.SetColumnSpan(ClubCard, s.TimeTrialOn ? 1 : 3);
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
        /// runner takes only a new port, so a choice it refused goes back at once.
        /// </summary>
        private void Change(Action<PluginSettings> change)
        {
            if (!_ready || _showing)
                return;
            _context?.Runner.ChangeSettings(change);
            Refresh();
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
                context.Log("Dashboard: loading the clubs failed: " + ex);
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

        // A click on either button. The radio group has already moved the mark, and Refresh puts it back when the
        // runner refused the change.
        private void Surface_Click(object sender, RoutedEventArgs e)
        {
            var wet = Wet.IsChecked == true;
            Change(s => s.TimeTrialWet = wet);
        }

        private void Rivals_Click(object sender, RoutedEventArgs e)
        {
            var board = AllPlayers.IsChecked == true ? TimeTrialBoard.Everyone : TimeTrialBoard.Friends;
            Change(s => s.TimeTrialBoard = board);
        }

        /// <summary>Shows the latest status again, so a control the runner did not act on goes back at once.</summary>
        private void Refresh()
        {
            if (_context != null)
                Show(_context.Runner.Status);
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
