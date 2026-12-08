using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>
    /// The app's log: one text file per day in the <c>logs</c> folder, named like <c>2026-12-08.log</c>, each line
    /// with its local time. The files of the last seven days are kept, today's included, and older ones are deleted
    /// when a day's first line is written. Safe to call from any thread.
    /// <para>
    /// It writes only the lines it is handed. Host and the app never put a token or a player's name in them.
    /// </para>
    /// </summary>
    public sealed class DailyLog
    {
        /// <summary>How many days of files are kept, today's included.</summary>
        public const int DaysKept = 7;

        private const string DayFormat = "yyyy-MM-dd";
        private const string Extension = ".log";

        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        private readonly string _folder;
        private readonly Func<DateTime> _now;
        private readonly object _lock = new object();
        private DateTime? _day;

        /// <param name="now">The local time. <see cref="DateTime.Now"/> if null.</param>
        public DailyLog(string folder, Func<DateTime>? now = null)
        {
            _folder = folder;
            _now = now ?? (() => DateTime.Now);
        }

        public string Folder => _folder;

        /// <summary>Adds one line. Never throws: a log that cannot be written loses the line.</summary>
        public void Write(string line) => TryWrite(line);

        /// <summary>Adds one line, as <see cref="Write"/> does, and says whether it reached the file.</summary>
        public bool TryWrite(string line)
        {
            lock (_lock)
            {
                var now = _now();
                try
                {
                    if (_day != now.Date)
                    {
                        Directory.CreateDirectory(_folder);
                        _day = now.Date;
                        DeleteOldDays(now.Date);
                    }
                    var path = Path.Combine(_folder, now.ToString(DayFormat, CultureInfo.InvariantCulture) + Extension);
                    File.AppendAllText(path, now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + line + Environment.NewLine, Utf8);
                    return true;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    // Nowhere to say so. The caller may try somewhere else.
                    return false;
                }
            }
        }

        private void DeleteOldDays(DateTime today)
        {
            var oldest = today.AddDays(-(DaysKept - 1));
            foreach (var path in Directory.GetFiles(_folder, "*" + Extension))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (!DateTime.TryParseExact(name, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) || day >= oldest)
                    continue;
                try
                {
                    File.Delete(path);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    // Tried again on the next day's first line.
                }
            }
        }
    }
}
