using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Core.RaceNet
{
    public enum RallyStatus
    {
        /// <summary>A status number the client does not know. Treated as not open.</summary>
        Unknown = -1,
        Upcoming = 0,
        Open = 1,
        Closed = 2,
    }

    /// <summary>A club and the rallies of its current championship, from the club call.</summary>
    public sealed class Club
    {
        public Club(string clubId, string clubName, IReadOnlyList<ClubRally> rallies)
        {
            ClubId = clubId;
            ClubName = clubName;
            Rallies = rallies;
        }

        public string ClubId { get; }

        public string ClubName { get; }

        /// <summary>Empty when the club has no current championship.</summary>
        public IReadOnlyList<ClubRally> Rallies { get; }

        /// <summary>
        /// Reads the club response. Rallies without an id or a status are left out.
        /// A club without a current championship has no rallies.
        /// </summary>
        internal static Club? Parse(JObject root, string requestedClubId)
        {
            var rallies = new List<ClubRally>();
            if (root["currentChampionship"] is JObject championship && championship["events"] is JArray events)
            {
                foreach (var item in events.OfType<JObject>())
                {
                    var rally = ClubRally.Parse(item);
                    if (rally != null)
                        rallies.Add(rally);
                }
            }
            return new Club(Json.Id(root["clubID"]) ?? requestedClubId, Json.Text(root["clubName"]) ?? "", rallies);
        }
    }

    /// <summary>One rally, which RaceNet calls an event.</summary>
    public sealed class ClubRally
    {
        public ClubRally(string rallyId, string location, RallyStatus status, int? vehicleClassId, IReadOnlyList<RallyStage> stages)
        {
            RallyId = rallyId;
            Location = location;
            Status = status;
            VehicleClassId = vehicleClassId;
            Stages = stages;
        }

        public string RallyId { get; }

        public string Location { get; }

        public RallyStatus Status { get; }

        /// <summary>The car class the rally requires, or null when the response does not fix one.</summary>
        public int? VehicleClassId { get; }

        /// <summary>The stages in rally order. A stage whose fields could not be read keeps its place with nulls.</summary>
        public IReadOnlyList<RallyStage> Stages { get; }

        internal static ClubRally? Parse(JObject item)
        {
            var id = Json.Id(item["id"]);
            var status = Json.Integer(item["status"]);
            if (id == null || status == null)
                return null;

            var settings = item["eventSettings"] as JObject;
            var stages = (item["stages"] as JArray)?.Select(RallyStage.Parse).ToList() ?? new List<RallyStage>();
            return new ClubRally(id, Json.Text(settings?["location"]) ?? "",
                status >= 0 && status <= 2 ? (RallyStatus)status.Value : RallyStatus.Unknown,
                Json.Integer(settings?["vehicleClassID"]), stages);
        }
    }

    /// <summary>One stage of a rally.</summary>
    public sealed class RallyStage
    {
        public RallyStage(string? leaderboardId, int? routeId, string routeName)
        {
            LeaderboardId = leaderboardId;
            RouteId = routeId;
            RouteName = routeName;
        }

        /// <summary>The id the board and splits calls take. Null if the response did not give one.</summary>
        public string? LeaderboardId { get; }

        /// <summary>Equals telemetry's <c>route_id</c>.</summary>
        public int? RouteId { get; }

        public string RouteName { get; }

        internal static RallyStage Parse(JToken token)
        {
            var item = token as JObject;
            var settings = item?["stageSettings"] as JObject;
            return new RallyStage(Json.Id(item?["leaderboardID"]), Json.Integer(settings?["routeID"]), Json.Text(settings?["route"]) ?? "");
        }
    }
}
