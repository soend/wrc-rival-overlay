using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Plugin.Logic
{
    /// <summary>
    /// The signed-in account's display name from RaceNet's <c>identity/secured</c> answer. The tower needs it for the
    /// Driver's row on a rally's first stage, before any board lists the Driver.
    /// <para>
    /// Nobody here has seen that answer yet, so this looks for the usual name fields at the top and one level down.
    /// The sign-in ticket should check it against a real response.
    /// </para>
    /// </summary>
    public static class AccountName
    {
        public const string Path = "identity/secured";

        private static readonly string[] Fields = { "displayName", "personaName", "name", "userName", "username", "nickname" };

        public static string? From(string? body)
        {
            if (string.IsNullOrWhiteSpace(body))
                return null;
            JToken root;
            try
            {
                root = JToken.Parse(body!);
            }
            catch (JsonException)
            {
                return null;
            }
            if (!(root is JObject top))
                return null;
            return Find(top) ?? top.Properties().Select(p => p.Value).OfType<JObject>().Select(Find).FirstOrDefault(n => n != null);
        }

        private static string? Find(JObject json)
        {
            foreach (var field in Fields)
            {
                var token = json.Properties().FirstOrDefault(p => string.Equals(p.Name, field, System.StringComparison.OrdinalIgnoreCase))?.Value;
                if (token != null && token.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)token))
                    return ((string)token!).Trim();
            }
            return null;
        }
    }
}
