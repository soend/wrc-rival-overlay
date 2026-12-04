using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.Time;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>
    /// Passes every request to another transport and, while saving is on, keeps a copy of each successful answer for
    /// making test fixtures. Each run of SimHub saves into its own folder under the root, named by the time of the
    /// first answer saved. In it, every answer with a body goes into a numbered file, and <c>requests.jsonl</c> lists
    /// each answer in order with its time, path, status and file. The same path asked twice is saved twice, since
    /// boards change while a rally runs.
    /// <para>
    /// Only answers with status 200 or 204 are saved, and the access token never is. A write that fails is logged
    /// once and changes nothing about the answer.
    /// </para>
    /// </summary>
    public sealed class SavingTransport : IRaceNetTransport
    {
        private readonly IRaceNetTransport _inner;
        private readonly string _root;
        private readonly Func<bool> _saving;
        private readonly IClock _clock;
        private readonly Action<string> _log;

        private readonly object _lock = new object();
        private string? _folder;
        private int _count;
        private bool _failed;

        /// <param name="root">The folder that holds one folder per run of SimHub.</param>
        /// <param name="saving">Read on every answer, so the setting applies at once.</param>
        public SavingTransport(IRaceNetTransport inner, string root, Func<bool> saving, IClock clock, Action<string>? log = null)
        {
            _inner = inner;
            _root = root;
            _saving = saving;
            _clock = clock;
            _log = log ?? (_ => { });
        }

        public async Task<RaceNetResponse> GetAsync(string path, string accessToken, CancellationToken cancellationToken)
        {
            var response = await _inner.GetAsync(path, accessToken, cancellationToken).ConfigureAwait(false);
            if ((response.StatusCode == 200 || response.StatusCode == 204) && _saving())
                Save(path, response);
            return response;
        }

        private void Save(string path, RaceNetResponse response)
        {
            lock (_lock)
            {
                try
                {
                    var at = _clock.UtcNow;
                    if (_folder == null)
                    {
                        var folder = Path.Combine(_root, at.ToLocalTime().ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture));
                        Directory.CreateDirectory(folder);
                        _folder = folder;
                    }

                    string? file = null;
                    if (response.Body != null)
                    {
                        file = (_count + 1).ToString("D4", CultureInfo.InvariantCulture) + ".json";
                        File.WriteAllText(Path.Combine(_folder, file), response.Body, new UTF8Encoding(false));
                    }
                    var line = new JObject
                    {
                        ["at"] = at.ToString("o", CultureInfo.InvariantCulture),
                        ["path"] = path,
                        ["status"] = response.StatusCode,
                        ["file"] = file,
                    }.ToString(Formatting.None);
                    File.AppendAllText(Path.Combine(_folder, "requests.jsonl"), line + "\n", new UTF8Encoding(false));
                    _count++;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    if (!_failed)
                        _log("Saving RaceNet data failed: " + e.Message);
                    _failed = true;
                }
            }
        }
    }
}
