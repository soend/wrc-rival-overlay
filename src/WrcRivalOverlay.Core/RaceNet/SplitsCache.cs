using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>
    /// Split durations kept on disk, one small file per leaderboard and driver, so a SimHub restart does not
    /// fetch them again. A finished result never changes, so files stay until their rally closes.
    /// Disk errors are swallowed: the cache only saves requests, it is never needed for correctness.
    /// </summary>
    public sealed class SplitsCache
    {
        // RaceNet ids are letters and digits. Anything else is not cached, which also keeps paths inside the folder.
        private static readonly Regex PlainId = new Regex("^[A-Za-z0-9]+$");

        private readonly string _folder;

        public SplitsCache(string folder)
        {
            _folder = folder;
        }

        /// <summary>The durations saved for this result, or null if none are held or the file cannot be read.</summary>
        public IReadOnlyList<long>? TryGet(string leaderboardId, string wrcPlayerId)
        {
            var path = PathFor(leaderboardId, wrcPlayerId);
            if (path == null)
                return null;
            try
            {
                if (!File.Exists(path))
                    return null;
                if (Json.ParseObject(File.ReadAllText(path))?["splitMs"] is not JArray array || array.Count == 0)
                    return null;
                if (array.Any(t => t.Type != JTokenType.Integer || (long)t < 0))
                    return null;
                return array.Select(t => (long)t).ToList();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }

        public void Save(string leaderboardId, string wrcPlayerId, IReadOnlyList<long> durations)
        {
            var path = PathFor(leaderboardId, wrcPlayerId);
            if (path == null || durations.Count == 0)
                return;
            var content = new JObject
            {
                ["leaderboardId"] = leaderboardId,
                ["wrcPlayerId"] = wrcPlayerId,
                ["splitMs"] = new JArray(durations.Cast<object>().ToArray()),
            };
            try
            {
                Directory.CreateDirectory(_folder);
                File.WriteAllText(path, content.ToString(Newtonsoft.Json.Formatting.None));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
            }
        }

        /// <summary>Deletes the splits held for every stage of the rallies that are closed.</summary>
        public void DeleteClosedRallies(IEnumerable<ClubRally> rallies)
        {
            var closed = rallies.Where(r => r.Status == RallyStatus.Closed)
                .SelectMany(r => r.Stages)
                .Select(s => s.LeaderboardId)
                .Where(id => id != null && PlainId.IsMatch(id))
                .ToList();
            try
            {
                if (!Directory.Exists(_folder))
                    return;
                foreach (var leaderboardId in closed)
                {
                    foreach (var file in Directory.GetFiles(_folder, leaderboardId + "_*.json"))
                        File.Delete(file);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
            }
        }

        private string? PathFor(string leaderboardId, string wrcPlayerId) =>
            PlainId.IsMatch(leaderboardId) && PlainId.IsMatch(wrcPlayerId)
                ? Path.Combine(_folder, leaderboardId + "_" + wrcPlayerId + ".json")
                : null;
    }
}
