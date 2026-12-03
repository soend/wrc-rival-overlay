using System.Collections.Generic;

namespace WrcRivalOverlay.Core.Rivals
{
    /// <summary>
    /// The split durations held for drivers on the current stage, keyed by RaceNet id.
    /// A driver is in one of three states: splits held, known to have none, or not fetched yet.
    /// </summary>
    public sealed class HeldSplits
    {
        private readonly Dictionary<string, IReadOnlyList<long>?> _byPlayer = new Dictionary<string, IReadOnlyList<long>?>();

        /// <summary>Records a fetched splits response. Null or empty durations mean RaceNet has no splits for that result.</summary>
        public void Add(string wrcPlayerId, IReadOnlyList<long>? durations) =>
            _byPlayer[wrcPlayerId] = durations == null || durations.Count == 0 ? null : durations;

        /// <summary>True once a response came back without split times.</summary>
        public bool IsKnownWithout(string wrcPlayerId) =>
            _byPlayer.TryGetValue(wrcPlayerId, out var durations) && durations == null;

        /// <summary>The durations, or null when none are held yet or RaceNet has none.</summary>
        public IReadOnlyList<long>? Get(string wrcPlayerId) =>
            _byPlayer.TryGetValue(wrcPlayerId, out var durations) ? durations : null;
    }
}
