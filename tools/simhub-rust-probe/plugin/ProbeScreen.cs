using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RivalTowerProbe
{
    /// <summary>The probe's page in SimHub: one button per test and the report as it grows.</summary>
    internal sealed class ProbeScreen : UserControl
    {
        private readonly TextBox _report = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            MinHeight = 320,
        };

        public ProbeScreen()
        {
            var buttons = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            buttons.Children.Add(Button("1. Start Rust server", StartServer));
            buttons.Children.Add(Button("2. Open its page", () => Process.Start($"http://127.0.0.1:{ProbePlugin.Port}/")));
            buttons.Children.Add(Button("3. Status", Status));
            buttons.Children.Add(Button("4. HTTPS call", Https));
            buttons.Children.Add(Button("5. Stop Rust server", StopServer));
            buttons.Children.Add(Button("6. Panic, caught", PanicCaught));
            buttons.Children.Add(Button("7. Panic on a Rust thread", PanicThread));
            buttons.Children.Add(Button("8. Panic, not caught (may close SimHub)", () =>
                Dangerous("panic, not caught", Native.probe_panic_uncaught), danger: true));
            buttons.Children.Add(Button("9. Memory fault (may close SimHub)", () =>
                Dangerous("memory fault", Native.probe_fault), danger: true));
            buttons.Children.Add(Button("Open report folder", () => Process.Start("explorer.exe", ProbeLog.Folder)));

            var panel = new DockPanel { Margin = new Thickness(12) };
            var title = new TextBlock
            {
                Text = "Rust probe. Follow the steps in the ticket, in order. The report is probe.log in the report folder.",
                Margin = new Thickness(0, 0, 0, 8),
                TextWrapping = TextWrapping.Wrap,
            };
            DockPanel.SetDock(title, Dock.Top);
            DockPanel.SetDock(buttons, Dock.Top);
            panel.Children.Add(title);
            panel.Children.Add(buttons);
            panel.Children.Add(_report);
            Content = panel;

            try
            {
                if (System.IO.File.Exists(ProbeLog.File))
                    _report.Text = System.IO.File.ReadAllText(ProbeLog.File);
            }
            catch (System.IO.IOException) { }
            Loaded += (s, e) => { ProbeLog.Written += OnWritten; _report.ScrollToEnd(); };
            Unloaded += (s, e) => ProbeLog.Written -= OnWritten;
        }

        private void OnWritten(string line) => Dispatcher.BeginInvoke(new Action(() =>
        {
            _report.AppendText(line + Environment.NewLine);
            _report.ScrollToEnd();
        }));

        private static Button Button(string text, Action action, bool danger = false)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(10, 4, 10, 4) };
            if (danger)
                button.Foreground = Brushes.OrangeRed;
            button.Click += (s, e) =>
            {
                if (!ProbePlugin.Loaded)
                {
                    ProbeLog.Write($"\"{text}\" pressed, but the Rust library is not loaded.");
                    return;
                }
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    ProbeLog.Write($"\"{text}\" threw: {ex}");
                }
            };
            return button;
        }

        private static void StartServer()
        {
            ProbePlugin.SetCallback();
            var code = Native.probe_start(ProbePlugin.Port);
            ProbeLog.Write(code == 0 ? $"OK: Rust server started on http://127.0.0.1:{ProbePlugin.Port}/."
                : code == 1 ? "The Rust server was already running."
                : code == -2 ? $"FAIL: port {ProbePlugin.Port} did not open. The reason is in the line above."
                : $"FAIL: probe_start returned {code}.");
        }

        private static void StopServer()
        {
            var code = Native.probe_stop();
            ProbeLog.Write(code == 0 ? "OK: Rust server stopped." : code == 1 ? "No Rust server was running." : $"FAIL: probe_stop returned {code}.");
        }

        private static void Status() =>
            ProbeLog.Write($"Status from Rust: {Native.Status()}. Callbacks counted in C#: {ProbePlugin.Callbacks}.");

        private static void Https()
        {
            ProbeLog.Write("HTTPS call from Rust to https://example.com/ ...");
            Task.Run(() => Checks.Run("HTTPS call", () =>
            {
                var answer = Native.HttpsGet("https://example.com/");
                return (answer.StartsWith("status 200", StringComparison.Ordinal), answer);
            }));
        }

        private static void PanicCaught()
        {
            var code = Native.probe_panic_caught();
            ProbeLog.Write(code == -1 ? "OK: Rust panicked, caught it at the boundary and returned its error value. SimHub is still running."
                : $"FAIL: expected -1, got {code}.");
        }

        private static void PanicThread()
        {
            var code = Native.probe_panic_thread();
            ProbeLog.Write(code == 0 ? "OK: a Rust thread panicked and ended. SimHub is still running."
                : $"FAIL: expected 0, got {code}.");
        }

        private static void Dangerous(string test, Action action)
        {
            var answer = MessageBox.Show(
                $"This test ({test}) is expected to close SimHub at once. Nothing is saved wrongly, but SimHub has to be started again.\n\nRun it?",
                "Rust probe", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.OK)
                return;
            Aftermath.Begin(test);
            ProbeLog.Write($"About to run the test \"{test}\". If no line follows this one, SimHub closed.");
            try
            {
                action();
                ProbeLog.Write($"RESULT: the test \"{test}\" returned and SimHub is still running.");
            }
            catch (Exception e)
            {
                ProbeLog.Write($"RESULT: the test \"{test}\" reached C# as an exception and SimHub is still running: {e.GetType().FullName}: {e.Message}");
            }
            Aftermath.Survived();
        }
    }
}
