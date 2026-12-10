using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Wpf;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// The window EA's sign-in page shows in, the app's copy of the plugin's. Built in code with no XAML and no handlers
    /// of its own, so nothing runs while it is being built. Its colours follow the app's light or dark theme.
    /// <see cref="AppWebViewSignInBrowser"/> drives it.
    /// </summary>
    internal sealed class SignInWindow : Window
    {
        private readonly TextBlock _line;
        private readonly TextBlock _address;

        public SignInWindow()
        {
            Title = "Sign in to RaceNet";
            Width = 560;
            Height = 780;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            _line = new TextBlock
            {
                Text = "Starting the browser.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(12, 8, 12, 8),
            };
            _line.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            // The window has no address bar. This line names the host, so the Driver can see who asks for the password.
            _address = new TextBlock
            {
                Text = "No page is showing.",
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(12, 0, 12, 8),
            };
            _address.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            View = new WebView2();
            var panel = new DockPanel();
            DockPanel.SetDock(_line, Dock.Top);
            DockPanel.SetDock(_address, Dock.Top);
            panel.Children.Add(_line);
            panel.Children.Add(_address);
            panel.Children.Add(View);
            Content = panel;
        }

        public WebView2 View { get; }

        public bool IsClosed { get; private set; }

        public void Say(string line) => _line.Text = line;

        public void ShowAddress(string line) => _address.Text = line;

        protected override void OnClosed(System.EventArgs e)
        {
            IsClosed = true;
            base.OnClosed(e);
        }
    }
}
