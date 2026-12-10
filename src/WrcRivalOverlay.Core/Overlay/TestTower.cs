using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.Time;

namespace WrcRivalOverlay.Core.Overlay
{
    /// <summary>One state of the test tower and how long it stays before the next.</summary>
    public sealed class TestTowerStep
    {
        public TestTowerStep(OverlayState state, TimeSpan duration)
        {
            State = state;
            Duration = duration;
        }

        public OverlayState State { get; }

        public TimeSpan Duration { get; }
    }

    /// <summary>
    /// A canned four-split stage for placing the tower in Streamlabs, fed through the same state object as a
    /// live stage. The names and times are made up.
    /// </summary>
    public sealed class TestTower
    {
        public const string DriverName = "Driver";
        public const string StageLabel = "SS1 Test tower";

        public static readonly TimeSpan SplitInterval = TimeSpan.FromSeconds(4);
        public static readonly TimeSpan HiddenPause = TimeSpan.FromSeconds(3);
        public static readonly TimeSpan StandingsPause = TimeSpan.FromSeconds(8);
        public const string RallyLabel = "Test rally";

        private readonly IClock _clock;
        private readonly Func<OverlayAppearance> _appearance;
        private readonly Func<TimeSpan> _resultHold;
        private readonly Func<int?> _standingsRows;
        private readonly Func<int> _rivalsPerSide;
        private readonly Func<TowerOrder> _order;

        /// <param name="appearance">Read again for every state, so appearance changes show while the tower runs.</param>
        /// <param name="resultHold">Read again on every pass.</param>
        /// <param name="standingsRows">
        /// How many rows the standings board lists, or null while the board is off. Read again for every state, like
        /// <paramref name="appearance"/>. Off when not given.
        /// </param>
        /// <param name="rivalsPerSide">Rivals per side, read again for every state. 2 when not given.</param>
        /// <param name="order">Tower order, read again for every state. Rally time when not given.</param>
        public TestTower(IClock clock, Func<OverlayAppearance> appearance, Func<TimeSpan> resultHold, Func<int?>? standingsRows = null,
            Func<int>? rivalsPerSide = null, Func<TowerOrder>? order = null)
        {
            _clock = clock;
            _appearance = appearance;
            _resultHold = resultHold;
            _standingsRows = standingsRows ?? (() => null);
            _rivalsPerSide = rivalsPerSide ?? (() => DefaultRivalsPerSide);
            _order = order ?? (() => TowerOrder.RallyTime);
        }

        /// <summary>
        /// Publishes the sequence over and over, waiting each step's duration on the clock, until cancelled.
        /// The task then ends cancelled.
        /// </summary>
        public async Task RunAsync(Action<OverlayState> publish, CancellationToken cancellationToken)
        {
            while (true)
            {
                var hold = _resultHold();
                // The sequence is built again for every step, so the board comes or goes on this pass. Turning it off
                // while it shows ends the pass early, and the next pass opens with its own hidden pause.
                for (var i = 0; ; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var steps = Sequence(_appearance(), hold, _standingsRows(), _rivalsPerSide(), _order());
                    if (i >= steps.Count)
                        break;
                    publish(steps[i].State);
                    await _clock.Delay(steps[i].Duration, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private const int DefaultRivalsPerSide = 2;
        private const int Splits = 4;
        private const int DriverPlace = 4;

        /// <summary>A made-up rival: the place and the overall gap going in, and the stage gap at each state.</summary>
        private sealed class TestRival
        {
            public TestRival(string name, int place, long goingInMs, int joinsAt, params long?[] stageGapsMs)
            {
                Name = name;
                Place = place;
                GoingInMs = goingInMs;
                JoinsAt = joinsAt;
                StageGapsMs = stageGapsMs;
            }

            public string Name { get; }

            public int Place { get; }

            /// <summary>Positive while the rival is ahead of the Driver, as on the tower.</summary>
            public long GoingInMs { get; }

            /// <summary>The first state the rival shows on, for the one whose splits arrive late.</summary>
            public int JoinsAt { get; }

            /// <summary>One per state, from before the first split to the finish. Null draws blank.</summary>
            public IReadOnlyList<long?> StageGapsMs { get; }
        }

        // Three ahead of the Driver going in and three behind, so Rivals per side has drivers to show at 1, 2 and 3.
        // Kask's splits do not match the stage's count, so the stage gap is blank until the finish.
        // Tamm's splits arrive late and he joins at split 2.
        private static readonly TestRival[] Rivals =
        {
            new TestRival("L. Saar", 1, 14_800, 0, null, -350, -820, -1_240, -1_610),
            new TestRival("M. Kask", 2, 6_200, 0, null, null, null, null, -760),
            new TestRival("K. Rebane", 3, 1_850, 0, null, -1_130, -2_240, -310, 480),
            new TestRival("Jüri Õun", 5, -950, 0, null, 420, 410, 1_320, 880),
            new TestRival("A. Tamm", 6, -4_300, 2, null, null, 900, 1_900, 2_150),
            new TestRival("T. Sepp", 7, -9_600, 0, null, 310, 560, 1_150, 1_480),
        };

        // The Driver's time at each state, and the place in the rally the position line gives there.
        private static readonly long?[] DriverTimesMs = { null, 62_418, 125_913, 191_204, 256_587 };
        private static readonly int[] DriverPositions = { 4, 4, 3, 5, 4 };

        /// <summary>
        /// Hidden, before the first split, three splits, the finish held for <paramref name="resultHold"/>,
        /// then hidden again. Along the way rows swap when an overall gap changes sign, one rival's stage
        /// gap stays blank until the finish, one rival joins late, and the position line holds, goes up and
        /// goes down. With <paramref name="standingsRows"/>, the rally standings follow the finish before the tower hides.
        /// <para>
        /// The rows follow <paramref name="rivalsPerSide"/> and <paramref name="order"/> as a real stage's do: the
        /// nearest drivers going in on each side, sorted by overall gap, or by stage gap with each driver keeping
        /// their own place.
        /// </para>
        /// </summary>
        public static IReadOnlyList<TestTowerStep> Sequence(OverlayAppearance appearance, TimeSpan resultHold, int? standingsRows = null,
            int rivalsPerSide = DefaultRivalsPerSide, TowerOrder order = TowerOrder.RallyTime)
        {
            var perSide = Math.Max(1, Math.Min(3, rivalsPerSide));
            var picked = Rivals.Where(r => Math.Abs(r.Place - DriverPlace) <= perSide).ToList();
            var byStage = order == TowerOrder.StageTime;

            TestTowerStep Shown(int done) =>
                new TestTowerStep(
                    new OverlayState(
                        done == 0 ? OverlayPhase.BeforeFirstSplit : done == Splits ? OverlayPhase.Finished : OverlayPhase.Running,
                        OverlaySource.Test, new OverlayStage(StageLabel, Splits, done), Rows(picked, done, byStage),
                        new OverlayPositionLine(DriverPositions[done], goingIn: DriverPlace), splitSeq: done, appearance,
                        order: byStage ? OverlayOrder.Stage : OverlayOrder.Rally),
                    done == Splits ? resultHold : SplitInterval);

            return new[] { new TestTowerStep(OverlayState.Hidden(OverlaySource.Test), HiddenPause) }
                .Concat(Enumerable.Range(0, Splits + 1).Select(Shown))
                .Concat(standingsRows is int rows ? new[] { new TestTowerStep(Standings(appearance, rows), StandingsPause) } : Array.Empty<TestTowerStep>())
                .Concat(new[] { new TestTowerStep(OverlayState.Hidden(OverlaySource.Test), HiddenPause) })
                .ToList();
        }

        /// <summary>
        /// The rows at one state, ordered and placed as <see cref="Field.Rows"/> does it on a stage after the first.
        /// A positive gap means the rival is ahead, a blank stage gap counts as level, and level rows keep the order
        /// going in.
        /// </summary>
        private static OverlayRow[] Rows(IEnumerable<TestRival> picked, int done, bool byStage)
        {
            var ordered = picked.Where(r => r.JoinsAt <= done)
                .Select(r => (Rival: (TestRival?)r, r.Place, StageGapMs: r.StageGapsMs[done]))
                .Concat(new[] { (Rival: (TestRival?)null, Place: DriverPlace, StageGapMs: (long?)null) })
                .OrderByDescending(r => r.Rival == null ? 0 : byStage ? r.StageGapMs ?? 0 : r.Rival.GoingInMs + (r.StageGapMs ?? 0))
                .ThenBy(r => r.Place)
                .ToList();
            // By stage gap each row keeps its driver's own place. By overall gap the places follow the rows.
            var places = byStage ? ordered.Select(r => r.Place).ToList() : ordered.Select(r => r.Place).OrderBy(p => p).ToList();
            return ordered.Select((r, i) => r.Rival == null
                    ? OverlayRow.Driver(places[i], DriverName, DriverTimesMs[done])
                    : OverlayRow.Rival(places[i], r.Rival.Name, r.StageGapMs, r.Rival.GoingInMs + (r.StageGapMs ?? 0)))
                .ToArray();
        }

        // Made up, like the stage's names. One more than the board can list, for the driver between it and the Driver.
        private static readonly string[] StandingsNames =
        {
            "L. Saar", "R. Mägi", "M. Kask", "P. Lepp", "K. Rebane", "Jüri Õun", "A. Tamm", "T. Sepp", "H. Kukk",
            "E. Ilves", "S. Pärn", "J. Kuusk", "O. Vaher", "I. Lõhmus", "V. Kivi", "G. Raud", "U. Org", "N. Aru",
            "D. Mets", "B. Laur", "C. Jõgi",
        };

        private const long LeaderTimeMs = 249_310;

        /// <summary>
        /// The rally standings after the test stage: the top <paramref name="rows"/> drivers, then the Driver set apart
        /// below them. That is the tallest board the real one draws, so the test tower shows whether it fits.
        /// </summary>
        private static OverlayState Standings(OverlayAppearance appearance, int rows)
        {
            rows = Math.Max(1, Math.Min(StandingsNames.Length - 1, rows));
            // The Driver's total is the finish's stage time, with the drivers ahead spread out below it.
            const long driverTimeMs = 256_587;
            var step = (driverTimeMs - LeaderTimeMs) / (rows + 1);
            var top = Enumerable.Range(0, rows).Select(i =>
            {
                var time = LeaderTimeMs + i * step + i * i * 7 % 300;
                return new OverlayStandingsRow(i + 1, StandingsNames[i], false, time, i == 0 ? (long?)null : time - LeaderTimeMs);
            });
            var driver = new OverlayStandingsRow(rows + 2, DriverName, true, driverTimeMs, driverTimeMs - LeaderTimeMs);
            return OverlayState.ShowStandings(OverlaySource.Test, new OverlayStage(RallyLabel, 6, 1),
                new OverlayStandings(OverlayStandingsOf.Rally, top.Concat(new[] { driver }).ToList()), appearance);
        }
    }
}
