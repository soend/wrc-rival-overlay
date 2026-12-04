using System;
using System.Collections.Generic;
using System.Linq;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.RaceNet;

namespace WrcRivalOverlay.Core.Gaps
{
    /// <summary>
    /// The drivers the Driver is placed among on the current stage, and every place the tower shows: the rows' places,
    /// the Driver's place going in and the projected place on the position line. One rule holds everywhere: the Driver
    /// goes ahead of anyone level with them.
    /// <para>
    /// In a club rally the field is the overall standings going into the stage, or nobody on a rally's first stage,
    /// and the projected place comes from the overall standings after the stage once they are held. In a Time Trial
    /// it is the board, which may be one page of a longer one.
    /// </para>
    /// </summary>
    public sealed class Field
    {
        private readonly bool _timeTrial;
        private readonly Board? _board;
        private readonly Board? _stageStandings;

        // Drivers with a RaceNet id in place order, the Driver among them when listed.
        private readonly IReadOnlyList<BoardEntry> _ordered;

        // Everyone ranked above the first entry, on a page of the board of everyone that does not start at the top.
        private readonly int _above;

        private Field(bool timeTrial, Board? board, string? driverId, Board? stageStandings)
        {
            _timeTrial = timeTrial;
            _board = board;
            _stageStandings = stageStandings;
            DriverId = driverId;
            var entries = board?.Entries ?? Array.Empty<BoardEntry>();
            var driver = driverId == null ? null : entries.FirstOrDefault(e => e.WrcPlayerId == driverId);
            DriverGoingInMs = timeTrial ? 0 : driver?.TimeAccumulatedMs ?? 0;
            _ordered = DriverAheadOfTies(entries.Where(e => e.WrcPlayerId != null).ToList(), driver, timeTrial);
            var ranked = entries.Where(e => e.Rank > 0).ToList();
            _above = timeTrial && ranked.Count > 0 ? ranked.Min(e => e.Rank) - 1 : 0;
        }

        /// <summary>A club rally's first stage: nobody has a place going in.</summary>
        public static Field FirstStage() => new Field(false, null, null, null);

        /// <summary>A later club rally stage, placed by the overall standings after the previous stage.</summary>
        /// <param name="driverId">The Driver's RaceNet id, or null when not known.</param>
        public static Field AfterStage(Board goingInStandings, string? driverId) => new Field(false, goingInStandings, driverId, null);

        /// <summary>A Time Trial board. The Driver is its player entry, and has no place going in without one.</summary>
        public static Field TimeTrial(Board board) =>
            new Field(true, board, board.Entries.FirstOrDefault(e => e.IsPlayerEntry)?.WrcPlayerId, null);

        /// <summary>
        /// The same field with the club rally's overall standings after the current stage, of the drivers who have
        /// finished it, for the projected place.
        /// </summary>
        public Field WithStageStandings(Board stageStandings) => new Field(_timeTrial, _board, DriverId, stageStandings);

        /// <summary>The Driver's RaceNet id, when the field lists the Driver or it was given.</summary>
        public string? DriverId { get; }

        /// <summary>The Driver's rally total going into the stage. Zero on a first stage, when not listed, and in a Time Trial.</summary>
        public long DriverGoingInMs { get; }

        /// <summary>
        /// The Driver's place going in. Null on a rally's first stage and when the Driver has no time on a Time Trial
        /// board. A Driver missing from the club standings is below everyone on them.
        /// </summary>
        public int? DriverGoingIn =>
            _board == null || _timeTrial && !_ordered.Any(e => e.WrcPlayerId == DriverId) ? (int?)null : PlaceOf(DriverId);

        /// <summary>The drivers with a RaceNet id in place order, the Driver among them when listed. Empty on a first stage.</summary>
        public IReadOnlyList<BoardEntry> Ordered => _ordered;

        /// <summary>A driver's place going in. A driver not in the field is below everyone in it.</summary>
        public int PlaceOf(string? wrcPlayerId)
        {
            var i = -1;
            for (var k = 0; wrcPlayerId != null && k < _ordered.Count; k++)
            {
                if (_ordered[k].WrcPlayerId == wrcPlayerId)
                {
                    i = k;
                    break;
                }
            }
            return _above + (i < 0 ? _ordered.Count : i) + 1;
        }

        /// <summary>
        /// One row per rival whose splits are in use, and one for the Driver, ordered by overall gap: rivals the Driver
        /// trails overall above the Driver's row, rivals the Driver leads below. Drivers level on overall time keep
        /// their going-in order, and on a first stage their pick order with the Driver last.
        /// <para>
        /// Positions are the going-in places of the drivers shown, handed out again in display order, so a Driver who
        /// moves past a rival takes that rival's place. On a first stage the rows are numbered from 1.
        /// </para>
        /// <para>
        /// In <see cref="TowerOrder.StageTime"/> on a club rally stage after the first, the rows are ordered by stage
        /// gap instead, and each keeps its driver's own place going in. The position line is not affected.
        /// </para>
        /// </summary>
        public IReadOnlyList<OverlayRow> Rows(StageComparison comparison, string driverName, TowerOrder order = TowerOrder.RallyTime)
        {
            var firstStage = _board == null;
            // On a first stage and in a Time Trial nobody has time going in, so both orders are the same.
            var byStage = order == TowerOrder.StageTime && !firstStage && !_timeTrial;
            var ordered = RowOrder(comparison, byStage);
            var places = firstStage
                ? Enumerable.Range(1, ordered.Count).ToList()
                : byStage
                ? ordered.Select(g => PlaceOf(g?.Rival.WrcPlayerId ?? DriverId)).ToList()
                : ordered.Select(g => PlaceOf(g?.Rival.WrcPlayerId ?? DriverId)).OrderBy(p => p).ToList();

            return ordered.Select((g, i) => g == null
                    ? OverlayRow.Driver(places[i], driverName, comparison.DriverTimeMs)
                    : OverlayRow.Rival(places[i], g.Rival.DisplayName, g.StageGapMs, g.OverallGapMs))
                .ToList();
        }

        /// <summary>
        /// The rivals whose splits are in use and the Driver, as null, in the tower's order: by overall gap, or by
        /// stage gap when <paramref name="byStage"/>.
        /// </summary>
        private List<RivalGap?> RowOrder(StageComparison comparison, bool byStage = false)
        {
            var firstStage = _board == null;

            // A positive gap means the rival is ahead. At zero the gap has not changed sign, so the going-in order
            // holds. On a first stage that puts the rivals above the Driver. A blank stage gap counts as level.
            return comparison.Gaps.Where(g => comparison.UsesSplitsOf(g.Rival.WrcPlayerId))
                .Select(g => (Gap: (RivalGap?)g, GapMs: byStage ? g.StageGapMs ?? 0 : g.OverallGapMs,
                    GoingIn: firstStage ? 0 : PlaceOf(g.Rival.WrcPlayerId)))
                .Concat(new[] { (Gap: (RivalGap?)null, GapMs: 0L, GoingIn: firstStage ? int.MaxValue : PlaceOf(DriverId)) })
                .OrderByDescending(r => r.GapMs)
                .ThenBy(r => r.GoingIn)
                .Select(r => r.Gap)
                .ToList();
        }

        /// <summary>
        /// The drivers the projected place counts as ahead: the rivals above the Driver's row on the tower, and of
        /// everyone else on <paramref name="board"/>, those whose time is lower than <paramref name="projectedMs"/>.
        /// </summary>
        private int Ahead(StageComparison comparison, Board board, long projectedMs, Func<BoardEntry, long> timeOf)
        {
            var order = RowOrder(comparison);
            var shown = new HashSet<string>(order.Where(g => g != null).Select(g => g!.Rival.WrcPlayerId));
            return order.IndexOf(null) + Others(board).Count(e => !shown.Contains(e.WrcPlayerId!) && timeOf(e) < projectedMs);
        }

        /// <summary>
        /// The position line for the comparison as it stands, or null when what it needs is not held. Before the
        /// first split it is the place going in, or null when there is none.
        /// <para>
        /// The rivals on the tower count as ahead or behind as their rows are placed, so the line always agrees with
        /// the tower. In a club rally the projected place is among the overall standings after the stage. In a Time Trial it is
        /// where the projected time would sit on the board, with how many drivers it is out of. Everyone placed above
        /// the page held is faster, and a time faster or slower than all of the page is a bound.
        /// </para>
        /// </summary>
        public PositionLine? Line(StageComparison comparison)
        {
            var goingIn = DriverGoingIn;
            var outOf = _timeTrial ? OutOf() : (int?)null;
            var projected = comparison.ProjectedStageTimeMs;
            if (projected == null)
                return goingIn == null ? null : new PositionLine(goingIn.Value, goingIn, outOf);

            if (_timeTrial)
            {
                var others = Others(_board!).ToList();
                var faster = Ahead(comparison, _board!, projected.Value, e => e.TimeMs);
                var bound = faster == 0 && _above > 0 ? PlaceBound.OrBetter
                    : others.Count > 0 && faster == others.Count && _board!.Next != null ? PlaceBound.OrWorse
                    : PlaceBound.Exact;
                return new PositionLine(1 + _above + faster, goingIn, outOf, bound);
            }

            if (_stageStandings == null)
                return null;
            var total = DriverGoingInMs + projected.Value;
            return new PositionLine(1 + Ahead(comparison, _stageStandings, total, e => e.TimeAccumulatedMs), goingIn);
        }

        /// <summary>Everyone on the board and the Driver.</summary>
        private int OutOf()
        {
            var listed = _ordered.Any(e => e.WrcPlayerId == DriverId);
            return _board!.TotalEntrantCount is int total ? total + (listed ? 0 : 1) : Others(_board).Count() + 1;
        }

        /// <summary>Drivers with a RaceNet id other than the Driver. Penalty-only entries have none.</summary>
        private IEnumerable<BoardEntry> Others(Board board) =>
            board.Entries.Where(e => e.WrcPlayerId != null && !e.IsPlayerEntry && e.WrcPlayerId != DriverId);

        /// <summary>The board's order, with the Driver moved up past anyone level with them.</summary>
        private static IReadOnlyList<BoardEntry> DriverAheadOfTies(List<BoardEntry> listed, BoardEntry? driver, bool timeTrial)
        {
            var i = driver == null ? -1 : listed.IndexOf(driver);
            if (i < 0)
                return listed;
            long TimeOf(BoardEntry e) => timeTrial ? e.TimeMs : e.TimeAccumulatedMs;
            while (i > 0 && TimeOf(listed[i - 1]) == TimeOf(driver!))
            {
                listed[i] = listed[i - 1];
                i--;
            }
            listed[i] = driver!;
            return listed;
        }
    }
}
