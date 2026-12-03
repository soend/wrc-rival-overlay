using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>
    /// One stage's board from the leaderboard call. With <c>SortCumulative=false</c> it is the stage results,
    /// with <c>true</c> it is the overall standings after that stage. The entries keep RaceNet's order.
    /// </summary>
    public sealed class Board
    {
        public Board(IReadOnlyList<BoardEntry> entries, bool isPlayerInLeaderboard = false, string? next = null,
            int? totalEntrantCount = null)
        {
            Entries = entries;
            IsPlayerInLeaderboard = isPlayerInLeaderboard;
            Next = next;
            TotalEntrantCount = totalEntrantCount;
        }

        public IReadOnlyList<BoardEntry> Entries { get; }

        public bool IsPlayerInLeaderboard { get; }

        /// <summary>The paging cursor, null on the last page.</summary>
        public string? Next { get; }

        /// <summary>How many drivers the whole board holds, across every page. Null when RaceNet does not say.</summary>
        public int? TotalEntrantCount { get; }

        /// <summary>
        /// The board with an id made from the place, such as "rank19", on every entry RaceNet sent without one. On a
        /// Time Trial board such an entry is a real time with splits, and rivals are keyed by id.
        /// </summary>
        public Board WithStandInIds() =>
            new Board(Entries.Select(e => e.WrcPlayerId != null ? e
                    : new BoardEntry(e.DisplayName, "rank" + e.Rank, e.LeaderboardId, e.Rank, e.TimeMs, e.TimeAccumulatedMs,
                        e.TimePenaltyMs, e.IsPlayerEntry, e.Splits)).ToList(),
                IsPlayerInLeaderboard, Next, TotalEntrantCount);

        /// <summary>The entry for this RaceNet id, or null. A null id never matches, so the penalty-only entries are never found.</summary>
        public BoardEntry? Find(string? wrcPlayerId) =>
            wrcPlayerId == null ? null : Entries.FirstOrDefault(e => e.WrcPlayerId == wrcPlayerId);

        /// <summary>Reads one page of the leaderboard response. Entries without a readable time are left out.</summary>
        public static Board Parse(string json) =>
            (JToken.Parse(json) is JObject root ? FromJson(root) : null) ?? new Board(Array.Empty<BoardEntry>());

        /// <summary>Reads one page, or returns null when it has no <c>entries</c> list.</summary>
        internal static Board? FromJson(JObject root)
        {
            if (root["entries"] is not JArray array)
                return null;

            var entries = new List<BoardEntry>();
            foreach (var item in array.OfType<JObject>())
            {
                var entry = ParseEntry(item);
                if (entry != null)
                    entries.Add(entry);
            }

            return new Board(entries, Json.Flag(root["isPlayerInLeaderboard"]), Json.Text(root["next"]),
                Json.Integer(root["totalEntrantCount"]));
        }

        private static BoardEntry? ParseEntry(JObject item)
        {
            var time = RaceNetTime.ParseBoardTime(Text(item, "time"));
            var accumulated = RaceNetTime.ParseBoardTime(Text(item, "timeAccumulated"));
            if (time == null || accumulated == null)
                return null;

            return new BoardEntry(
                Text(item, "displayName") ?? "",
                Text(item, "wrcPlayerId"),
                Text(item, "leaderboardId"),
                Json.Integer(item["rank"]) ?? 0,
                time.Value,
                accumulated.Value,
                RaceNetTime.ParseBoardTime(Text(item, "timePenalty")) ?? 0,
                Json.Flag(item["playerEntry"]),
                ParseSplits(item["splits"]));
        }

        /// <summary>The <c>splits</c> list of a Time Trial entry. Null when it is missing, empty, or holds a time that cannot be read.</summary>
        private static IReadOnlyList<long>? ParseSplits(JToken? token)
        {
            if (token is not JArray array || array.Count == 0)
                return null;
            var durations = new List<long>();
            foreach (var item in array)
            {
                var duration = RaceNetTime.ParseBoardTime(Json.Text(item));
                if (duration == null)
                    return null;
                durations.Add(duration.Value);
            }
            return durations;
        }

        private static string? Text(JObject item, string name) => Json.Text(item[name]);
    }
}
