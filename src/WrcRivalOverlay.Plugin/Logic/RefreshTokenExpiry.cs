using System;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Plugin.Logic
{
    /// <summary>
    /// Reads when a RaceNet refresh token runs out. The token is a JWT, and the live check found its <c>exp</c> 24 hours
    /// after issue. Only the time is read, never logged with the token.
    /// </summary>
    public static class RefreshTokenExpiry
    {
        /// <summary>The token's <c>exp</c>, or null when the token is not a JWT with one.</summary>
        public static DateTimeOffset? Of(string? token)
        {
            if (token == null)
                return null;
            var parts = token.Split('.');
            if (parts.Length != 3)
                return null;
            try
            {
                var payload = parts[1].Replace('-', '+').Replace('_', '/');
                payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
                var json = JObject.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
                if (json["exp"] is JValue { Type: JTokenType.Integer or JTokenType.Float } exp)
                    return DateTimeOffset.FromUnixTimeSeconds((long)exp.Value<double>());
            }
            catch (Exception e) when (e is FormatException || e is JsonException || e is ArgumentException || e is InvalidCastException
                                      || e is OverflowException)
            {
            }
            return null;
        }
    }
}
