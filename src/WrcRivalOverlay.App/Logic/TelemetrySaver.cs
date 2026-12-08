using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>
    /// "Save telemetry": while <see cref="On"/>, every datagram the listener receives goes into one
    /// <see cref="TelemetrySaveFile"/> per run of the app, in the <c>telemetry-saves</c> folder. The file is made the
    /// first time saving is switched on, so a run that never saves leaves none. Switching it off and on again carries on
    /// in the same file. Safe to call from any thread.
    /// <para>Log lines start with <c>Save telemetry: </c>.</para>
    /// </summary>
    public sealed class TelemetrySaver : IDisposable
    {
        /// <summary>How long written lines may wait in memory before they go to the disk.</summary>
        public const long FlushEveryMilliseconds = 1000;

        private readonly string _folder;
        private readonly Func<DateTime> _now;
        private readonly Action<string> _log;
        private readonly object _lock = new object();
        private TelemetrySaveWriter? _writer;
        private bool _on;
        private long? _lastFlush;
        private bool _failed;
        private bool _disposed;

        /// <param name="now">The local time, which names the file. <see cref="DateTime.Now"/> if null.</param>
        public TelemetrySaver(string folder, Func<DateTime>? now, Action<string> log)
        {
            _folder = folder;
            _now = now ?? (() => DateTime.Now);
            _log = log;
        }

        /// <summary>The file of this run, or null before saving was first switched on.</summary>
        public string? FilePath { get; private set; }

        /// <summary>Whether datagrams are saved now. Switching it off writes what is held to the disk.</summary>
        public bool On
        {
            get
            {
                lock (_lock)
                    return _on;
            }
            set
            {
                lock (_lock)
                {
                    if (_disposed || _failed || value == _on)
                        return;
                    _on = value;
                    if (!value)
                        Flush();
                }
            }
        }

        /// <param name="milliseconds">Milliseconds since the app started.</param>
        /// <param name="datagram">The datagram as it arrived, whatever it holds.</param>
        public void Write(long milliseconds, byte[] datagram)
        {
            lock (_lock)
            {
                if (!_on || _disposed)
                    return;
                try
                {
                    var writer = _writer ??= Open();
                    writer.Write(milliseconds, datagram);
                    if (_lastFlush == null || milliseconds - _lastFlush.Value >= FlushEveryMilliseconds)
                    {
                        writer.Flush();
                        _lastFlush = milliseconds;
                    }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    _log("Save telemetry: writing " + (FilePath ?? "the file") + " failed, so saving is off until the app starts again: " + e.Message);
                    _on = false;
                    _failed = true;
                    Close();
                }
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed)
                    return;
                _disposed = true;
                _on = false;
                Close();
            }
        }

        private TelemetrySaveWriter Open()
        {
            Directory.CreateDirectory(_folder);
            FilePath = Path.Combine(_folder, "telemetry-" + _now().ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture) + ".txt");
            var stream = new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            return new TelemetrySaveWriter(new StreamWriter(stream, new UTF8Encoding(false)));
        }

        private void Flush()
        {
            try
            {
                _writer?.Flush();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                _log("Save telemetry: writing " + FilePath + " failed: " + e.Message);
            }
        }

        private void Close()
        {
            var writer = _writer;
            _writer = null;
            try
            {
                writer?.Dispose();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                _log("Save telemetry: closing " + FilePath + " failed: " + e.Message);
            }
        }
    }
}
