using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Plugin.Logic
{
    /// <summary>Encrypts and decrypts the stored sign-in. Windows data protection for the current user in the plugin.</summary>
    public interface ITokenProtector
    {
        byte[] Protect(byte[] plain);

        /// <summary>Throws when the data was not protected by this protector, for instance by another Windows user.</summary>
        byte[] Unprotect(byte[] protectedData);
    }

    /// <summary>What <see cref="TokenStore.Load"/> found.</summary>
    public sealed class StoredSignIn
    {
        public StoredSignIn(string? refreshToken, DateTimeOffset? savedAt, string? problem)
        {
            RefreshToken = refreshToken;
            SavedAt = savedAt;
            Problem = problem;
        }

        /// <summary>The stored refresh token, or null when there is none or it could not be read.</summary>
        public string? RefreshToken { get; }

        public DateTimeOffset? SavedAt { get; }

        /// <summary>Why a file that exists could not be read, or null. Never contains the token.</summary>
        public string? Problem { get; }
    }

    /// <summary>
    /// Keeps the RaceNet refresh token between runs of SimHub, in its own file apart from the settings. The file holds
    /// a small JSON document, version, token and time saved, encrypted as a whole by the protector. Nothing else is
    /// stored: access tokens stay in memory.
    /// </summary>
    public sealed class TokenStore
    {
        private const int Version = 1;

        private readonly ITokenProtector _protector;
        private readonly object _lock = new object();

        public TokenStore(string path, ITokenProtector protector)
        {
            FilePath = path;
            _protector = protector;
        }

        public string FilePath { get; }

        public StoredSignIn Load()
        {
            lock (_lock)
            {
                if (!File.Exists(FilePath))
                    return new StoredSignIn(null, null, null);
                byte[] plain;
                try
                {
                    plain = _protector.Unprotect(File.ReadAllBytes(FilePath));
                }
                catch (Exception e)
                {
                    return new StoredSignIn(null, null,
                        "the stored sign-in could not be decrypted, perhaps another Windows user saved it (" + e.GetType().Name + ")");
                }
                JObject json;
                try
                {
                    json = JObject.Parse(Encoding.UTF8.GetString(plain));
                }
                catch (JsonException)
                {
                    return new StoredSignIn(null, null, "the stored sign-in does not read");
                }
                if (json["version"] is not JValue { Type: JTokenType.Integer } version || version.Value<int>() != Version)
                    return new StoredSignIn(null, null, "the stored sign-in has an unknown format");
                var token = json["refreshToken"]?.Type == JTokenType.String ? RaceNetTokenProvider.Clean((string?)json["refreshToken"]) : null;
                if (token == null)
                    return new StoredSignIn(null, null, "the stored sign-in holds no token");
                DateTimeOffset? savedAt = null;
                if (json["savedAt"]?.Type == JTokenType.Date)
                    savedAt = json["savedAt"]!.Value<DateTime>();
                else if (json["savedAt"]?.Type == JTokenType.String
                         && DateTimeOffset.TryParse((string?)json["savedAt"], System.Globalization.CultureInfo.InvariantCulture,
                             System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed))
                    savedAt = parsed;
                return new StoredSignIn(token, savedAt, null);
            }
        }

        /// <summary>Replaces the stored token. The file is written next to the old one and then swapped in.</summary>
        public void Save(string refreshToken, DateTimeOffset savedAt)
        {
            var json = new JObject
            {
                ["version"] = Version,
                ["refreshToken"] = refreshToken,
                ["savedAt"] = savedAt.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            };
            var data = _protector.Protect(Encoding.UTF8.GetBytes(json.ToString(Formatting.None)));
            lock (_lock)
            {
                var folder = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(folder))
                    Directory.CreateDirectory(folder);
                var temp = FilePath + ".new";
                File.WriteAllBytes(temp, data);
                if (File.Exists(FilePath))
                    File.Replace(temp, FilePath, null);
                else
                    File.Move(temp, FilePath);
            }
        }

        /// <summary>Deletes the stored token. Returns false when there was none.</summary>
        public bool Delete()
        {
            lock (_lock)
            {
                if (File.Exists(FilePath + ".new"))
                    File.Delete(FilePath + ".new");
                if (!File.Exists(FilePath))
                    return false;
                File.Delete(FilePath);
                return true;
            }
        }
    }
}
