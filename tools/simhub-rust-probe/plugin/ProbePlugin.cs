using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using GameReaderCommon;
using SimHub.Plugins;

namespace RivalTowerProbe
{
    /// <summary>
    /// A throwaway SimHub plugin that loads a Rust library and reports how it behaves inside SimHub.
    /// It reads no telemetry values and changes nothing in SimHub or the game.
    /// </summary>
    [PluginDescription("Test tool: loads a Rust library inside SimHub and reports what happens. Remove it after the test.")]
    [PluginAuthor("soend")]
    [PluginName("Rust probe")]
    public sealed class ProbePlugin : IPlugin, IDataPlugin, IWPFSettingsV2
    {
        public const ushort Port = 28123;
        private const int TimedCalls = 2000;

        // SimHub builds the plugin again when the game changes. The library stays loaded for the whole run of SimHub.
        private static bool _loaded;
        private static string _loadedFrom = "";
        private static readonly ProbeCallback Callback = OnCallback;
        private static long _callbacks;

        private long _pushes;
        private long _pushTicks;
        private bool _pushFailed;

        public PluginManager PluginManager { get; set; } = null!;

        public ImageSource PictureIcon { get; } = Icon();

        public string LeftMenuTitle => "Rust probe";

        public static bool Loaded => _loaded;

        private static ImageSource Icon()
        {
            var image = new DrawingImage(new GeometryDrawing(Brushes.OrangeRed, null, new RectangleGeometry(new System.Windows.Rect(0, 0, 16, 16))));
            image.Freeze();
            return image;
        }

        public static long Callbacks => Interlocked.Read(ref _callbacks);

        public void Init(PluginManager pluginManager)
        {
            try
            {
                ProbeLog.Write("---- The probe plugin started.");
                ProbeLog.Write($"SimHub process is {(Environment.Is64BitProcess ? "64-bit" : "32-bit")}, Windows is " +
                    $"{(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")}, pointer size {IntPtr.Size}.");
                var exe = Process.GetCurrentProcess().MainModule;
                if (exe != null)
                    ProbeLog.Write($"Process file {exe.FileName}, version {exe.FileVersionInfo.FileVersion}.");
                ProbeLog.Write($".NET runtime {Environment.Version}, Windows {Environment.OSVersion.Version}.");
                Aftermath.Report();
                if (!_loaded)
                    Load();
                else
                    ProbeLog.Write("SimHub built the plugin again. The Rust library is still loaded from " + _loadedFrom + ".");
                if (_loaded)
                    Checks.Basic();
            }
            catch (Exception e)
            {
                ProbeLog.Write("Init failed: " + e);
            }
        }

        private static void Load()
        {
            var folder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
            var path = Path.Combine(folder, "RivalTowerProbe", Environment.Is64BitProcess ? "x64" : "x86", "rival_probe.dll");
            ProbeLog.Write("Loading " + path);
            if (!File.Exists(path))
            {
                ProbeLog.Write("FAIL: that file is not there. Copy the RivalTowerProbe folder next to RivalTowerProbe.dll.");
                return;
            }
            var error = Native.Load(path);
            if (error != null)
            {
                ProbeLog.Write("FAIL: " + error);
                return;
            }
            try
            {
                var version = Native.Init(ProbeLog.File);
                _loaded = true;
                _loadedFrom = path;
                ProbeLog.Write($"OK: the Rust library loaded and answered. Boundary version {version}.");
            }
            catch (Exception e) when (e is DllNotFoundException || e is BadImageFormatException || e is EntryPointNotFoundException)
            {
                ProbeLog.Write("FAIL: the library loaded by path, but the first call did not find it: " + e);
            }
        }

        public unsafe void DataUpdate(PluginManager pluginManager, ref GameData data)
        {
            if (!_loaded || _pushFailed || !data.GameRunning)
                return;
            try
            {
                var sample = new ProbeSample { GameMode = 1, StageCurrentTime = 12.5, PacketUid = _pushes, RouteId = 7, StageProgress = 0.5 };
                var start = Stopwatch.GetTimestamp();
                Native.probe_push(&sample);
                var took = Stopwatch.GetTimestamp() - start;
                if (_pushes == 0)
                    ProbeLog.Write($"First per-frame call into Rust, from SimHub's thread {Thread.CurrentThread.ManagedThreadId}.");
                _pushes++;
                if (_pushes <= TimedCalls)
                {
                    _pushTicks += took;
                    if (_pushes == TimedCalls)
                    {
                        var ns = _pushTicks * 1_000_000_000.0 / Stopwatch.Frequency / TimedCalls;
                        ProbeLog.Write(string.Format(CultureInfo.InvariantCulture,
                            "OK: {0} per-frame calls into Rust, {1:F0} ns each on average.", TimedCalls, ns));
                    }
                }
            }
            catch (Exception e)
            {
                _pushFailed = true;
                ProbeLog.Write("FAIL: the per-frame call threw: " + e);
            }
        }

        public void End(PluginManager pluginManager)
        {
            if (!_loaded)
                return;
            try
            {
                Native.probe_set_callback(null);
                var stopped = Native.probe_stop();
                ProbeLog.Write($"SimHub ended the plugin. probe_stop returned {stopped} (0 stopped, 1 nothing was running).");
            }
            catch (Exception e)
            {
                ProbeLog.Write("End failed: " + e);
            }
        }

        public System.Windows.Controls.Control GetWPFSettingsControl(PluginManager pluginManager) => new ProbeScreen();

        /// <summary>Hands Rust the callback. The static field keeps the delegate alive for as long as Rust may call it.</summary>
        public static void SetCallback() => Native.probe_set_callback(Callback);

        private static void OnCallback(IntPtr text, int len)
        {
            try
            {
                if (Interlocked.Increment(ref _callbacks) == 1)
                    ProbeLog.Write($"OK: first callback from a Rust thread into C#: \"{Native.Text(text, len)}\", " +
                        $"on managed thread {Thread.CurrentThread.ManagedThreadId}.");
            }
            catch (Exception)
            {
                // An exception must not travel back into Rust.
            }
        }
    }

    /// <summary>The checks that are safe to run by themselves as soon as the library has loaded.</summary>
    internal static class Checks
    {
        public static void Basic()
        {
            Run("pointer size", () =>
            {
                var bits = Native.probe_pointer_bits();
                return (bits == IntPtr.Size * 8, $"Rust was built for {bits}-bit, the process is {IntPtr.Size * 8}-bit");
            });
            Run("a plain call", () =>
            {
                var sum = Native.probe_add(40, 2);
                return (sum == 42, $"probe_add(40, 2) = {sum}");
            });
            Run("text both ways", () =>
            {
                const string sent = "Jõgeva ö 日本 🏁";
                var back = Native.Echo(sent);
                return (back == "13 chars: " + sent, $"sent \"{sent}\", got \"{back}\"");
            });
            Run("struct layout", () =>
            {
                var rustSize = Native.probe_sample_size();
                var netSize = Marshal.SizeOf(typeof(ProbeSample));
                var rustOffsets = Native.SampleOffsets();
                var netOffsets = string.Join(",", new[] { "GameMode", "StageCurrentTime", "Shakedown", "PacketUid", "RouteId", "StageProgress" }
                    .Select(f => Marshal.OffsetOf(typeof(ProbeSample), f).ToInt32().ToString(CultureInfo.InvariantCulture)));
                return (rustSize == netSize && rustOffsets == netOffsets,
                    $"size Rust {rustSize} / .NET {netSize}, offsets Rust {rustOffsets} / .NET {netOffsets}");
            });
            Run("struct values", () =>
            {
                var sample = new ProbeSample { GameMode = 3, StageCurrentTime = 123.5, Shakedown = 1, PacketUid = 9_000_000_000, RouteId = 77, StageProgress = 0.25 };
                var seen = Native.SampleRead(sample);
                return (seen == "3,123.5,1,9000000000,77,0.25", $"Rust read {seen}, expected 3,123.5,1,9000000000,77,0.25");
            });
        }

        public static void Run(string name, Func<(bool ok, string detail)> check)
        {
            try
            {
                var (ok, detail) = check();
                ProbeLog.Write($"{(ok ? "OK" : "FAIL")}: {name}: {detail}.");
            }
            catch (Exception e)
            {
                ProbeLog.Write($"FAIL: {name} threw: {e}");
            }
        }
    }

    /// <summary>
    /// What Windows and SimHub recorded when a failure test ended SimHub. A marker file written just before the
    /// test tells the next start which test it was.
    /// </summary>
    internal static class Aftermath
    {
        private static readonly string Marker = Path.Combine(ProbeLog.Folder, "test-running.txt");
        private static readonly string SimHubTail = Path.Combine(ProbeLog.Folder, "simhub-log-tail.txt");

        public static void Begin(string test)
        {
            Directory.CreateDirectory(ProbeLog.Folder);
            File.WriteAllText(Marker, test);
        }

        public static void Survived()
        {
            try { File.Delete(Marker); } catch (IOException) { }
        }

        public static void Report()
        {
            if (!File.Exists(Marker))
                return;
            try
            {
                var test = File.ReadAllText(Marker).Trim();
                var since = File.GetLastWriteTime(Marker).AddMinutes(-1);
                ProbeLog.Write($"RESULT: the last run of SimHub ended during the test \"{test}\". SimHub did not survive it.");
                WindowsEvents(since);
                SimHubLog();
            }
            catch (Exception e)
            {
                ProbeLog.Write("Reading what the crash left behind failed: " + e);
            }
            finally
            {
                Survived();
            }
        }

        private static void WindowsEvents(DateTime since)
        {
            var found = 0;
            using (var log = new EventLog("Application"))
            {
                for (var i = log.Entries.Count - 1; i >= 0 && found < 6; i--)
                {
                    var entry = log.Entries[i];
                    if (entry.TimeGenerated < since)
                        break;
                    var source = entry.Source ?? "";
                    if (source != "Application Error" && source != ".NET Runtime" && source != "Windows Error Reporting")
                        continue;
                    var message = entry.Message ?? "";
                    if (message.IndexOf("SimHub", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    found++;
                    if (message.Length > 1800)
                        message = message.Substring(0, 1800) + " [cut]";
                    ProbeLog.Write($"Windows event, source \"{source}\", id {entry.InstanceId & 0xFFFF}, at " +
                        entry.TimeGenerated.ToUniversalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "Z: " +
                        message.Replace("\r", "").Replace("\n", " | "));
                }
            }
            ProbeLog.Write($"Windows Application log entries about SimHub since the test: {found}.");
        }

        private static void SimHubLog()
        {
            var folder = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "", "Logs");
            if (!Directory.Exists(folder))
            {
                ProbeLog.Write("No Logs folder next to SimHub, so no SimHub log was copied.");
                return;
            }
            var files = new DirectoryInfo(folder).GetFiles("SimHub*").OrderByDescending(f => f.LastWriteTimeUtc).Take(3).ToList();
            using (var writer = new StreamWriter(SimHubTail, append: true))
            {
                foreach (var file in files)
                {
                    writer.WriteLine($"==== {file.Name}, last written {file.LastWriteTimeUtc:HH:mm:ss}Z, last 80 lines");
                    string[] lines;
                    using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(stream))
                        lines = reader.ReadToEnd().Split('\n');
                    // The real plugin's lines are left out. They can name the RaceNet account.
                    foreach (var line in lines.Skip(Math.Max(0, lines.Length - 80)).Where(l => l.IndexOf("WRC rival tower", StringComparison.Ordinal) < 0))
                        writer.WriteLine(ProbeLog.Scrub(line.TrimEnd('\r')));
                }
            }
            ProbeLog.Write($"Copied the end of {files.Count} SimHub log file(s) to simhub-log-tail.txt: " +
                string.Join(", ", files.Select(f => f.Name)) + ".");
        }
    }
}
