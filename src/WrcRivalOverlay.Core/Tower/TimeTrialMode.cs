using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Rivals;
using WrcRivalOverlay.Core.Telemetry;

namespace WrcRivalOverlay.Core.Tower
{
    /// <summary>
    /// A Time Trial run against the friends board or the board of everyone. One call gives the best times on the board
    /// with their splits, and the rivals are the drivers nearest the Driver's own best. The route's name for the label
    /// is fetched after, so it never holds the tower up.
    /// </summary>
    internal sealed class TimeTrialMode : RunMode
    {
        private readonly StageStarted _started;
        private readonly RaceNetClient _client;
        private readonly Func<TowerSettings> _settings;
        private readonly Dictionary<int, string> _routeNames;
        private readonly bool _wet;
        private readonly bool _everyone;
        private string? _routeName;

        /// <param name="routeNames">Route names seen this run of SimHub, so a stage has its label from the first sample. Read and written under the lock.</param>
        public TimeTrialMode(StageRun run, StageStarted started, RaceNetClient client, Func<TowerSettings> settings, Dictionary<int, string> routeNames)
            : base(run)
        {
            _started = started;
            _client = client;
            _settings = settings;
            _routeNames = routeNames;
            _wet = settings().TimeTrialWet;
            _everyone = settings().TimeTrialBoard == TimeTrialBoard.Everyone;
        }

        public override OverlayMode Mode => OverlayMode.TimeTrial;

        public override OverlayAmong? Among => _everyone ? OverlayAmong.Everyone : (OverlayAmong?)null;

        /// <summary>The header label, such as "TT Bergsøytjønn".</summary>
        private string Label => _routeName == null ? "Time Trial" : "TT " + _routeName;

        /// <summary>For the status line.</summary>
        private TimeTrialRoute Described => new TimeTrialRoute(_started.RouteId, _routeName, _wet, _everyone);

        public override async Task LoadAsync()
        {
            var run = Run;
            lock (run.Lock)
            {
                if (!run.IsCurrent)
                    return;
                _routeName = _routeNames.TryGetValue(_started.RouteId, out var known) ? known : null;
                run.Label = Label;
                run.SetStatus(new TowerStatus(TowerStatusKind.Matched, timeTrial: Described));
            }

            var board = _everyone
                ? await _client.GetEveryoneBoardAsync(_started.RouteId, _started.VehicleClassId, _wet, run.Token, run.RetryUntil).ConfigureAwait(false)
                : await _client.GetFriendsBoardAsync(_started.RouteId, _started.VehicleClassId, _wet, run.Token, run.RetryUntil).ConfigureAwait(false);
            lock (run.Lock)
            {
                if (!run.IsCurrent)
                    return;
                if (!board.IsSuccess)
                {
                    run.SetStatus(new TowerStatus(board.Failure == RaceNetFailure.SignIn ? TowerStatusKind.SignInNeeded : TowerStatusKind.RaceNetError,
                        error: board.Error, timeTrial: Described));
                    return;
                }

                var driver = board.Value!.Entries.FirstOrDefault(e => e.IsPlayerEntry);
                run.DriverId = driver?.WrcPlayerId;
                run.DriverName = driver?.DisplayName;
                var field = run.Field = Field.TimeTrial(board.Value);
                var rivals = RivalSelection.PickOnTimeTrialBoard(field, board.Value, _settings().ClampedRivalsPerSide);
                if (rivals.Count == 0)
                {
                    run.SetStatus(new TowerStatus(_everyone ? TowerStatusKind.NoTimeTrialTimes : TowerStatusKind.NoFriendTimes,
                        timeTrial: Described));
                }
                else
                {
                    run.SetStatus(new TowerStatus(TowerStatusKind.Matched, rivals: rivals.Select(r => r.DisplayName).ToList(), timeTrial: Described));
                    run.RivalsPicked(rivals, RivalSelection.SplitsOn(board.Value));
                }
            }

            if (_routeName != null)
                return;
            var names = await _client.GetRouteNamesAsync(run.Token, run.RetryUntil).ConfigureAwait(false);
            lock (run.Lock)
            {
                var name = names.IsSuccess ? names.Value!.Find(_started.RouteId) : null;
                if (name == null)
                    return;
                _routeNames[_started.RouteId] = name;
                if (!run.IsCurrent)
                    return;
                _routeName = name;
                run.Label = Label;
                var status = run.Status;
                run.SetStatus(new TowerStatus(status.Kind, rivals: status.Rivals, error: status.Error, timeTrial: Described));
                run.Publish();
            }
        }

        /// <summary>The run may have set a new best, so the next run asks for the board again.</summary>
        public override void Finished() => _client.ForgetTimeTrialBoards(_started.RouteId, _started.VehicleClassId, _wet);

        public override TowerStatus Retired() => new TowerStatus(TowerStatusKind.Retired, rivals: Run.RivalNames, timeTrial: Described);
    }
}
