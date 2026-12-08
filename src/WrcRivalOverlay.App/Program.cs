using System;
using System.IO;
using System.Threading.Tasks;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Windows;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// Where the app starts. It makes the log first, so even a failure while starting is written down. Only one copy
    /// runs: a second copy wakes the first, which comes to the front, and exits. The first copy holds the running
    /// signal the plugin looks for, and drops it last, after the app has handed the tower over.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        public static int Main()
        {
            var paths = new PluginPaths(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            var log = new DailyLog(paths.LogsFolder);
            var crashes = new CrashLog(log, Path.Combine(paths.DataFolder, "crash.txt"));
            AppDomain.CurrentDomain.UnhandledException += (s, e) => crashes.Write(
                e.IsTerminating ? "on a thread, and the app ends" : "on a thread",
                e.ExceptionObject as Exception ?? new InvalidOperationException(Convert.ToString(e.ExceptionObject, System.Globalization.CultureInfo.InvariantCulture)));
            TaskScheduler.UnobservedTaskException += (s, e) => crashes.Write("in a task nobody waited for", e.Exception);

            AppRunningSignal? running = null;
            try
            {
                running = AppRunningSignal.TryHold();
                if (running == null)
                {
                    var woken = AppWakeSignal.Wake();
                    log.Write(woken
                        ? "Another copy of the app runs. It was asked to come to the front, and this copy exits."
                        : "Another copy of the app runs but could not be woken, perhaps because it runs as administrator. This copy exits.");
                    return 0;
                }
                var app = new App(paths, log, crashes);
                app.InitializeComponent();
                return app.Run();
            }
            catch (Exception e)
            {
                crashes.Write("in the app's main thread", e);
                return 1;
            }
            finally
            {
                // Last of all: the plugin may take the tower back once this is gone.
                running?.Dispose();
            }
        }
    }
}
