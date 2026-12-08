using System.Windows;
using FluentWindow = Wpf.Ui.Controls.FluentWindow;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// The exit question, a small window of its own so the live pictures cannot draw over it, and Exit in the tray menu
    /// works while the main window is hidden. Shown with <c>ShowDialog</c>: true means Exit; Cancel, Esc and its X mean
    /// stay.
    /// </summary>
    internal sealed partial class ExitWindow : FluentWindow
    {
        public ExitWindow()
        {
            InitializeComponent();
            Loaded += (s, e) => CancelButton.Focus();
        }

        private void Exit_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
