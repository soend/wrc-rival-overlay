using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>Route names by route id, from the <c>routes</c> object of RaceNet's values call.</summary>
    public sealed class RouteNames
    {
        private readonly Dictionary<int, string> _byId;

        public RouteNames(Dictionary<int, string> byId)
        {
            _byId = byId;
        }

        public int Count => _byId.Count;

        /// <summary>The route's name, or null when RaceNet does not list it.</summary>
        public string? Find(int routeId) => _byId.TryGetValue(routeId, out var name) ? name : null;

        /// <summary>Reads the values response, or returns null when it has no <c>routes</c> object.</summary>
        internal static RouteNames? FromJson(JObject root)
        {
            if (root["routes"] is not JObject routes)
                return null;
            var byId = new Dictionary<int, string>();
            foreach (var route in routes.Properties())
            {
                var name = Json.Text(route.Value);
                if (int.TryParse(route.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && !string.IsNullOrWhiteSpace(name))
                    byId[id] = name!.Trim();
            }
            return new RouteNames(byId);
        }
    }
}
