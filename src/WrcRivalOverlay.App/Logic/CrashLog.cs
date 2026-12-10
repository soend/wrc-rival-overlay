using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>
    /// Writes an exception that ends the app, or nearly did, into the log. When the log cannot take it, the exception
    /// goes into <c>crash.txt</c> instead, so a crash at start-up leaves a trace even when the logs folder is the
    /// problem. Every line starts with <see cref="Lead"/>, which is what to search a log for. Never throws.
    /// </summary>
    public sealed class CrashLog
    {
        /// <summary>The words every crash line starts with.</summary>
        public const string Lead = "Unhandled exception";

        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        private readonly DailyLog _log;
        private readonly string _crashFile;
        private readonly Func<DateTime> _now;
        private readonly object _lock = new object();

        /// <param name="crashFile"><c>crash.txt</c> next to the logs folder.</param>
        /// <param name="now">The local time. <see cref="DateTime.Now"/> if null.</param>
        public CrashLog(DailyLog log, string crashFile, Func<DateTime>? now = null)
        {
            _log = log;
            _crashFile = crashFile;
            _now = now ?? (() => DateTime.Now);
        }

        /// <param name="where">Where it was caught, such as "at start-up" or "on the UI thread".</param>
        public void Write(string where, Exception exception)
        {
            var line = Lead + " " + where + ": " + exception;
            if (_log.TryWrite(line))
                return;
            lock (_lock)
            {
                try
                {
                    var time = _now().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                    File.AppendAllText(_crashFile, time + " " + line + Environment.NewLine, Utf8);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    // Neither file can be written. There is nowhere left to say it.
                }
            }
        }
    }
}
