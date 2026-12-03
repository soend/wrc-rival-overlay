using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>One of the Driver's clubs from the memberships call.</summary>
    public sealed class ClubMembership
    {
        public ClubMembership(string clubId, string clubName, bool isActiveNow)
        {
            ClubId = clubId;
            ClubName = clubName;
            IsActiveNow = isActiveNow;
        }

        public string ClubId { get; }

        public string ClubName { get; }

        /// <summary>True when the club's current championship is running now.</summary>
        public bool IsActiveNow { get; }

        /// <summary>
        /// Reads the memberships response. Returns null when it has no <c>activeMemberships</c> list.
        /// Memberships without a club id are left out.
        /// </summary>
        internal static IReadOnlyList<ClubMembership>? ParseList(JToken root)
        {
            if (root["activeMemberships"] is not JArray array)
                return null;

            var clubs = new List<ClubMembership>();
            foreach (var item in array.OfType<JObject>())
            {
                var id = Json.Id(item["clubID"]);
                if (id == null)
                    continue;
                clubs.Add(new ClubMembership(id, Json.Text(item["clubName"]) ?? "",
                    Json.Flag(item["currentChampionshipSummary"] is JObject summary ? summary["isActiveNow"] : null)));
            }
            return clubs;
        }
    }
}
