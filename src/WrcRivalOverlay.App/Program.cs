using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Host;
using WrcRivalOverlay.Windows;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// Where the app starts. The DLLs travel inside the exe, so <see cref="Main"/> first sets up where they come from
    /// and touches nothing that lives in one. <see cref="Run"/> then makes the log first, so even a failure while
    /// starting is written down. Only one copy runs: a second copy wakes the first, which comes to the front, and
    /// exits. The first copy holds the running signal the plugin looks for, and drops it last, after the app has handed
    /// the tower over.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        public static int Main()
        {
            // PluginPaths.LibrariesFolder names the same folder, and it lives in a DLL that cannot load yet.
            var libraries = EmbeddedLibraries.From(typeof(Program).Assembly, Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WrcRivalOverlay", "lib"));
            libraries.Attach();
            try
            {
                return Run(libraries);
            }
            catch (Exception e) when (e is IOException || e is BadImageFormatException || e is TypeLoadException)
            {
                // A DLL did not load, so there is no log to write to. The window is all that is left.
                var cause = libraries.Failure ?? e;
                MessageBox.Show(
                    "WRC Rival Overlay could not start.\n\nIt unpacks its files into\n" + libraries.Folder
                        + "\nand loads them from there. That failed:\n\n" + cause.GetType().Name + ": " + cause.Message,
                    "WRC Rival Overlay", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }

        // Kept out of Main: .NET loads the DLLs a method names before the method's first line runs.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Run(EmbeddedLibraries libraries)
        {
            var paths = new PluginPaths(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            var log = new DailyLog(paths.LogsFolder);
            log.Write(libraries.Unpacked ? "DLLs: unpacked from the exe into " + libraries.Folder : "DLLs: beside the exe.");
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
                // No other copy runs now, so nothing loads from an earlier build's folder.
                libraries.RemoveOtherBuilds();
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
