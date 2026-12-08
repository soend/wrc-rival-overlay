using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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

        /// <param name="appearance">Read again for every state, so appearance changes show while the tower runs.</param>
        /// <param name="resultHold">Read again on every pass.</param>
        /// <param name="standingsRows">
        /// How many rows the standings board lists, or null while the board is off. Read again for every state, like
        /// <paramref name="appearance"/>. Off when not given.
        /// </param>
        public TestTower(IClock clock, Func<OverlayAppearance> appearance, Func<TimeSpan> resultHold, Func<int?>? standingsRows = null)
        {
            _clock = clock;
            _appearance = appearance;
            _resultHold = resultHold;
            _standingsRows = standingsRows ?? (() => null);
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
                    var steps = Sequence(_appearance(), hold, _standingsRows());
                    if (i >= steps.Count)
                        break;
                    publish(steps[i].State);
                    await _clock.Delay(steps[i].Duration, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        /// Hidden, before the first split, three splits, the finish held for <paramref name="resultHold"/>,
        /// then hidden again. Along the way rows swap when an overall gap changes sign, one rival's stage
        /// gap stays blank until the finish, one rival joins late, and the position line holds, goes up and
        /// goes down. With <paramref name="standingsRows"/>, the rally standings follow the finish before the tower hides.
        /// </summary>
        public static IReadOnlyList<TestTowerStep> Sequence(OverlayAppearance appearance, TimeSpan resultHold, int? standingsRows = null)
        {
            const int splits = 4;
            OverlayState Shown(OverlayPhase phase, int done, OverlayRow[] rows, int position) =>
                new OverlayState(phase, OverlaySource.Test, new OverlayStage(StageLabel, splits, done), rows,
                    new OverlayPositionLine(position, goingIn: 4), splitSeq: done, appearance);

            // Going in: Kask P2 +6.200, Rebane P3 +1.850, the Driver P4, Jüri Õun P5 -0.950, Tamm P6 -4.300.
            // Kask's splits do not match the stage's count, so the stage gap is blank until the finish.
            // Tamm's splits arrive late and he joins at split 2.
            return new[]
            {
                new TestTowerStep(OverlayState.Hidden(OverlaySource.Test), HiddenPause),
                new TestTowerStep(Shown(OverlayPhase.BeforeFirstSplit, 0, new[]
                {
                    OverlayRow.Rival(2, "M. Kask", null, 6_200),
                    OverlayRow.Rival(3, "K. Rebane", null, 1_850),
                    OverlayRow.Driver(4, DriverName, null),
                    OverlayRow.Rival(5, "Jüri Õun", null, -950),
                }, position: 4), SplitInterval),
                new TestTowerStep(Shown(OverlayPhase.Running, 1, new[]
                {
                    OverlayRow.Rival(2, "M. Kask", null, 6_200),
                    OverlayRow.Rival(3, "K. Rebane", -1_130, 720),
                    OverlayRow.Driver(4, DriverName, 62_418),
                    OverlayRow.Rival(5, "Jüri Õun", 420, -530),
                }, position: 4), SplitInterval),
                new TestTowerStep(Shown(OverlayPhase.Running, 2, new[]
                {
                    OverlayRow.Rival(2, "M. Kask", null, 6_200),
                    OverlayRow.Driver(3, DriverName, 125_913),
                    OverlayRow.Rival(4, "K. Rebane", -2_240, -390),
                    OverlayRow.Rival(5, "Jüri Õun", 410, -540),
                    OverlayRow.Rival(6, "A. Tamm", 900, -3_400),
                }, position: 3), SplitInterval),
                new TestTowerStep(Shown(OverlayPhase.Running, 3, new[]
                {
                    OverlayRow.Rival(2, "M. Kask", null, 6_200),
                    OverlayRow.Rival(3, "K. Rebane", -310, 1_540),
                    OverlayRow.Rival(4, "Jüri Õun", 1_320, 370),
                    OverlayRow.Driver(5, DriverName, 191_204),
                    OverlayRow.Rival(6, "A. Tamm", 1_900, -2_400),
                }, position: 5), SplitInterval),
                new TestTowerStep(Shown(OverlayPhase.Finished, 4, new[]
                {
                    OverlayRow.Rival(2, "M. Kask", -760, 5_440),
                    OverlayRow.Rival(3, "K. Rebane", 480, 2_330),
                    OverlayRow.Driver(4, DriverName, 256_587),
                    OverlayRow.Rival(5, "Jüri Õun", 880, -70),
                    OverlayRow.Rival(6, "A. Tamm", 2_150, -2_150),
                }, position: 4), resultHold),
            }.Concat(standingsRows is int rows ? new[] { new TestTowerStep(Standings(appearance, rows), StandingsPause) } : Array.Empty<TestTowerStep>())
            .Concat(new[] { new TestTowerStep(OverlayState.Hidden(OverlaySource.Test), HiddenPause) })
            .ToList();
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
