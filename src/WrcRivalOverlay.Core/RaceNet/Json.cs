using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>Type-checked reads of single JSON values. Each gives null or false for a missing or wrong-typed value.</summary>
    internal static class Json
    {
        /// <summary>Parses a response body. Null for text that is not JSON or not a JSON object.</summary>
        public static JObject? ParseObject(string? body)
        {
            if (string.IsNullOrWhiteSpace(body))
                return null;
            try
            {
                using var reader = new JsonTextReader(new System.IO.StringReader(body!)) { DateParseHandling = DateParseHandling.None };
                return JToken.ReadFrom(reader) as JObject;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public static string? Text(JToken? token) => token?.Type == JTokenType.String ? (string?)token : null;

        public static bool Flag(JToken? token) => token?.Type == JTokenType.Boolean && (bool)token;

        public static int? Integer(JToken? token)
        {
            if (token?.Type != JTokenType.Integer)
                return null;
            var value = (long)token;
            return value >= int.MinValue && value <= int.MaxValue ? (int)value : (int?)null;
        }

        /// <summary>An id RaceNet sends as a string, or sometimes as a number.</summary>
        public static string? Id(JToken? token)
        {
            if (token?.Type == JTokenType.Integer)
                return ((long)token).ToString(CultureInfo.InvariantCulture);
            var text = Text(token);
            return string.IsNullOrEmpty(text) ? null : text;
        }
    }
}
