using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>Reads the ghost call. Only <c>sectorTimes</c> is kept.</summary>
    public static class SplitsResponse
    {
        /// <summary>
        /// The duration of each split in milliseconds, or null when the response has no split times.
        /// One unreadable time makes the whole list null, since a partial list would give wrong cumulative times.
        /// </summary>
        public static IReadOnlyList<long>? ParseSplitDurations(string json) => FromJson(JToken.Parse(json));

        internal static IReadOnlyList<long>? FromJson(JToken root)
        {
            if (root.SelectToken("data.player.performanceAnalysisMetadata.sectorTimes") is not JArray times || times.Count == 0)
                return null;

            var durations = new List<long>(times.Count);
            foreach (var time in times)
            {
                var ms = time.Type == JTokenType.String ? RaceNetTime.ParseSplitTime((string?)time) : null;
                if (ms == null)
                    return null;
                durations.Add(ms.Value);
            }
            return durations;
        }
    }
}
