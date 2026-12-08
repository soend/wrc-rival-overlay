using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Host
{
    /// <summary>A release of the plugin on GitHub, such as <c>v1.0.2</c>.</summary>
    public sealed class PluginRelease
    {
        private static readonly Regex TagPattern = new Regex(@"^v?([0-9]{1,5})\.([0-9]{1,5})\.([0-9]{1,5})$");

        private PluginRelease(string tag, Version version)
        {
            Tag = tag;
            Version = version;
            Page = new Uri(UpdateChecker.ReleasesPage + "tag/" + tag);
        }

        /// <summary>The git tag, such as <c>v1.0.2</c>.</summary>
        public string Tag { get; }

        public Version Version { get; }

        /// <summary>The release's page on GitHub, with the zip to download.</summary>
        public Uri Page { get; }

        /// <summary>The release for a tag such as <c>v1.0.2</c>, or null when the tag is not three numbers.</summary>
        public static PluginRelease? FromTag(string? tag)
        {
            var version = ParseVersion(tag);
            return version == null ? null : new PluginRelease(tag!.Trim(), version);
        }

        /// <summary><c>v1.0.2</c> or <c>1.0.2</c> as a version, or null for anything else, pre-releases included.</summary>
        public static Version? ParseVersion(string? tag)
        {
            var match = TagPattern.Match(tag?.Trim() ?? "");
            if (!match.Success)
                return null;
            int Part(int i) => int.Parse(match.Groups[i].Value, CultureInfo.InvariantCulture);
            return new Version(Part(1), Part(2), Part(3));
        }
    }

    /// <summary>
    /// Asks GitHub for the plugin's latest release when SimHub starts and every <see cref="Interval"/> after that. A
    /// release newer than the installed one becomes <see cref="Available"/> for the settings screen, and is handed to
    /// the notification once: the tag notified last is kept in a file, so a restart of SimHub does not repeat it.
    /// <para>
    /// A plugin built from source has no release version and never asks. Nothing is sent to GitHub apart from the
    /// request itself.
    /// </para>
    /// <para>Log lines start with <c>Update check: </c>.</para>
    /// </summary>
    public sealed class UpdateChecker
    {
        public const string ReleasesPage = "https://github.com/soend/wrc-rival-overlay/releases/";

        /// <summary>GitHub's latest release, which leaves out drafts and pre-releases.</summary>
        public static readonly Uri LatestReleaseApi = new Uri("https://api.github.com/repos/soend/wrc-rival-overlay/releases/latest");

        public static readonly TimeSpan Interval = TimeSpan.FromHours(12);

        /// <summary>The text of the notification about a new release. Both hosts show it.</summary>
        public const string NoticeText = "Click here for the download page. Your settings and RaceNet sign-in are kept when you update.";

        /// <summary>The title of the notification about <paramref name="release"/>.</summary>
        public static string NoticeTitle(PluginRelease release) => $"WRC rival tower {release.Tag} is out";

        private readonly Version? _installed;
        private readonly HttpClient _http;
        private readonly string _notifiedFile;
        private readonly Action<PluginRelease> _notify;
        private readonly Action<string> _log;
        private Timer? _timer;
        private int _checking;
        private volatile PluginRelease? _available;

        /// <param name="installed">The release tag the plugin was built for, or null when it was built from source.</param>
        /// <param name="notifiedFile">Holds the tag notified last.</param>
        /// <param name="notify">Raises the Windows notification. Called at most once per release.</param>
        public UpdateChecker(string? installed, HttpClient http, string notifiedFile, Action<PluginRelease> notify, Action<string> log)
        {
            _installed = PluginRelease.ParseVersion(installed);
            _http = http;
            _notifiedFile = notifiedFile;
            _notify = notify;
            _log = log;
        }

        /// <summary>A release newer than the installed one, or null.</summary>
        public PluginRelease? Available => _available;

        /// <summary>Raised on a thread pool thread each time a check finds a newer release.</summary>
        public event Action<PluginRelease>? Found;

        /// <summary>Checks now and then every <see cref="Interval"/>. Calling it again does nothing.</summary>
        public void Start()
        {
            if (_installed == null)
            {
                _log("Update check: off, this build has no release version.");
                return;
            }
            if (Interlocked.CompareExchange(ref _timer, new Timer(_ => _ = CheckAsync(), null, Timeout.Infinite, Timeout.Infinite), null) == null)
                _timer!.Change(TimeSpan.Zero, Interval);
        }

        /// <summary>One check. Never throws: a failure is logged and the next check tries again.</summary>
        public async Task CheckAsync()
        {
            if (_installed == null || Interlocked.Exchange(ref _checking, 1) == 1)
                return;
            try
            {
                var latest = await Latest().ConfigureAwait(false);
                if (latest == null || latest.Version <= _installed)
                    return;
                _available = latest;
                Found?.Invoke(latest);
                if (ReadNotified() == latest.Tag)
                    return;
                _log($"Update check: {latest.Tag} is out.");
                _notify(latest);
                WriteNotified(latest.Tag);
            }
            catch (Exception e)
            {
                _log("Update check: failed: " + e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                Interlocked.Exchange(ref _checking, 0);
            }
        }

        private async Task<PluginRelease?> Latest()
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi))
            {
                // GitHub's API turns away requests without a user agent.
                request.Headers.UserAgent.ParseAdd("WrcRivalTower");
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                using (var response = await _http.SendAsync(request).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        _log($"Update check: GitHub answered {(int)response.StatusCode}.");
                        return null;
                    }
                    var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    string? tag;
                    try
                    {
                        tag = (string?)JObject.Parse(body)["tag_name"];
                    }
                    catch (Exception e) when (e is JsonException || e is InvalidCastException || e is ArgumentException)
                    {
                        _log("Update check: GitHub's answer was not a release.");
                        return null;
                    }
                    var release = PluginRelease.FromTag(tag);
                    if (release == null)
                        _log($"Update check: the latest release's tag \"{tag}\" is not a version.");
                    return release;
                }
            }
        }

        private string? ReadNotified()
        {
            try
            {
                return File.Exists(_notifiedFile) ? File.ReadAllText(_notifiedFile).Trim() : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }

        private void WriteNotified(string tag)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_notifiedFile)!);
                File.WriteAllText(_notifiedFile, tag);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                _log("Update check: could not save the notified version: " + e.Message);
            }
        }
    }
}
