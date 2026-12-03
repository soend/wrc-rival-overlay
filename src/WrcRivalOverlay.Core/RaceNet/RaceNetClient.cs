using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.Time;

namespace WrcRivalOverlay.Core.RaceNet
{
    /// <summary>
    /// The one place that calls RaceNet. It applies the spec's calling rules and parses every response defensively:
    /// no call throws because of what RaceNet sent or failed to send.
    /// <para>
    /// Every call makes one attempt unless it is given a <c>retryUntil</c> token. Then a failed request is retried
    /// with waits of 2, 4, 8, 16, then 30 seconds until that token is cancelled, and the call returns its last failure.
    /// A sign-in failure is never retried.
    /// </para>
    /// </summary>
    [SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
        Justification = "The only disposable field is a SemaphoreSlim. It has nothing to free unless something reads AvailableWaitHandle, and nothing does.")]
    [SuppressMessage("Design", "CA1068:CancellationToken parameters must come last",
        Justification = "retryUntil is a second token with its own job. Callers pass both tokens by position, so swapping the order would still compile and mix them up.")]
    public sealed class RaceNetClient
    {
        private const string MembershipsPath = "wrc2023clubs/memberships/active?take=20&skip=0&includeChampionship=true";
        private const string Unreadable = "RaceNet sent a response the overlay cannot read";

        private readonly IRaceNetTransport _transport;
        private readonly IAccessTokenProvider _tokens;
        private readonly IClock _clock;

        // Retries for a call given a retryUntil token.
        private static readonly TimeSpan FirstRetryWait = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan LongestRetryWait = TimeSpan.FromSeconds(30);

        // One request at a time, starts at least half a second apart, and none before a slow-down answer allows.
        private static readonly TimeSpan Spacing = TimeSpan.FromMilliseconds(500);
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private DateTimeOffset _lastStart = DateTimeOffset.MinValue;
        private DateTimeOffset _notBefore = DateTimeOffset.MinValue;

        private static readonly TimeSpan ListLifetime = TimeSpan.FromMinutes(10);

        // Short, so quick restarts of a Time Trial run ask once, and a rival's new time still shows up soon.
        private static readonly TimeSpan TimeTrialBoardLifetime = TimeSpan.FromMinutes(2);
        private readonly Dictionary<string, HeldList> _lists = new Dictionary<string, HeldList>();

        private readonly SplitsCache? _splitsCache;

        // Splits fetched this run of SimHub, by leaderboard and driver, in front of the cache on disk.
        private readonly Dictionary<string, IReadOnlyList<long>> _splits = new Dictionary<string, IReadOnlyList<long>>();

        /// <param name="splitsCache">Where splits are kept between runs. Without one, every splits call goes to RaceNet.</param>
        public RaceNetClient(IRaceNetTransport transport, IAccessTokenProvider tokens, IClock clock, SplitsCache? splitsCache = null)
        {
            _transport = transport;
            _tokens = tokens;
            _clock = clock;
            _splitsCache = splitsCache;
        }

        /// <summary>The Driver's clubs.</summary>
        public Task<RaceNetResult<IReadOnlyList<ClubMembership>>> GetClubsAsync(CancellationToken cancellationToken = default, CancellationToken? retryUntil = null) =>
            GetListAsync(MembershipsPath, ClubMembership.ParseList, cancellationToken, retryUntil);

        /// <summary>
        /// A club's current championship: its rallies and their stages. Each time it comes from RaceNet rather than
        /// memory, the splits kept on disk for the club's closed rallies are deleted.
        /// </summary>
        public Task<RaceNetResult<Club>> GetClubAsync(string clubId, CancellationToken cancellationToken = default, CancellationToken? retryUntil = null) =>
            GetListAsync($"wrc2023clubs/{Uri.EscapeDataString(clubId)}?includeChampionship=true", root => Club.Parse(root, clubId), cancellationToken, retryUntil,
                fetched: club => _splitsCache?.DeleteClosedRallies(club.Rallies));

        /// <summary>
        /// A stage's board, every page joined. With <paramref name="cumulative"/> false it is the stage results,
        /// with true the overall standings after that stage. The joined board has no <c>Next</c>.
        /// </summary>
        public async Task<RaceNetResult<Board>> GetBoardAsync(string clubId, string leaderboardId, bool cumulative,
            CancellationToken cancellationToken = default, CancellationToken? retryUntil = null)
        {
            var firstPath = $"wrc2023clubs/{Uri.EscapeDataString(clubId)}/leaderboard/{Uri.EscapeDataString(leaderboardId)}" +
                $"?SortCumulative={(cumulative ? "true" : "false")}&MaxResultCount=20&FocusOnMe=false&Platform=0";
            var entries = new List<BoardEntry>();
            var isPlayerInLeaderboard = false;
            var cursorsSeen = new HashSet<string>();
            var path = firstPath;
            while (true)
            {
                var page = Read(await GetJsonAsync(path, cancellationToken, retryUntil).ConfigureAwait(false), Board.FromJson);
                if (!page.IsSuccess)
                    return page;
                entries.AddRange(page.Value!.Entries);
                isPlayerInLeaderboard |= page.Value.IsPlayerInLeaderboard;

                // A cursor seen before would loop forever, so the board ends there.
                var next = page.Value.Next;
                if (string.IsNullOrEmpty(next) || !cursorsSeen.Add(next!))
                    break;
                path = firstPath + "&Cursor=" + Uri.EscapeDataString(next);
            }
            return RaceNetResult<Board>.Success(new Board(entries, isPlayerInLeaderboard));
        }

        /// <summary>
        /// The Time Trial board of the Driver's friends for a route, car class and surface, fastest first. It lists
        /// the Driver's own best too, and every entry carries its splits. A combination nobody has driven answers
        /// with no content, which reads as an empty board. Held in memory for two minutes.
        /// </summary>
        public Task<RaceNetResult<Board>> GetFriendsBoardAsync(int routeId, int vehicleClassId, bool wet,
            CancellationToken cancellationToken = default, CancellationToken? retryUntil = null) =>
            GetListAsync(FriendsBoardPath(routeId, vehicleClassId, wet), ReadTimeTrialBoard, cancellationToken, retryUntil, TimeTrialBoardLifetime);

        /// <summary>
        /// The Time Trial board of every player for a route, car class and surface: one page of 20 around the Driver's
        /// own best, or the fastest 20 when the Driver has no time there. It says how many players the whole board
        /// holds. Entries carry their splits, and one RaceNet sends without an id gets one made from its place.
        /// Held in memory for two minutes.
        /// </summary>
        public Task<RaceNetResult<Board>> GetEveryoneBoardAsync(int routeId, int vehicleClassId, bool wet,
            CancellationToken cancellationToken = default, CancellationToken? retryUntil = null) =>
            GetListAsync(EveryoneBoardPath(routeId, vehicleClassId, wet), ReadTimeTrialBoard, cancellationToken, retryUntil, TimeTrialBoardLifetime);

        /// <summary>Drops both held Time Trial boards, so the next call asks RaceNet. Call it when the Driver finishes a Time Trial run.</summary>
        public void ForgetTimeTrialBoards(int routeId, int vehicleClassId, bool wet)
        {
            lock (_lists)
            {
                _lists.Remove(FriendsBoardPath(routeId, vehicleClassId, wet));
                _lists.Remove(EveryoneBoardPath(routeId, vehicleClassId, wet));
            }
        }

        // A combination nobody has driven answers with no content.
        private static Board? ReadTimeTrialBoard(JObject root) =>
            root.Count == 0 ? new Board(Array.Empty<BoardEntry>()) : Board.FromJson(root)?.WithStandInIds();

        /// <summary>RaceNet's route names by route id, for a Time Trial stage's label. Held in memory for ten minutes.</summary>
        public Task<RaceNetResult<RouteNames>> GetRouteNamesAsync(CancellationToken cancellationToken = default, CancellationToken? retryUntil = null) =>
            GetListAsync("wrc2023Stats/values", RouteNames.FromJson, cancellationToken, retryUntil);

        // RaceNet takes MaxResultCount from 1 to 20 here and returns every friend whatever it says.
        private static string FriendsBoardPath(int routeId, int vehicleClassId, bool wet) =>
            $"wrc2023Stats/leaderboard/{routeId}/{vehicleClassId}/{(wet ? 1 : 0)}/friends?platform=0&MaxResultCount=20";

        // Here MaxResultCount does limit the page, and RaceNet refuses more than 20.
        private static string EveryoneBoardPath(int routeId, int vehicleClassId, bool wet) =>
            $"wrc2023Stats/leaderboard/{routeId}/{vehicleClassId}/{(wet ? 1 : 0)}?maxResultCount=20&focusOnMe=true&platform=0";

        /// <summary>
        /// One driver's split durations on a stage, if this client already holds them, in memory or on disk. It never
        /// asks RaceNet, so it returns at once. Null when they are not held.
        /// </summary>
        public IReadOnlyList<long>? SplitsHeld(string leaderboardId, string wrcPlayerId)
        {
            var key = leaderboardId + "/" + wrcPlayerId;
            lock (_splits)
            {
                if (_splits.TryGetValue(key, out var inMemory))
                    return inMemory;
            }
            var onDisk = _splitsCache?.TryGet(leaderboardId, wrcPlayerId);
            if (onDisk != null)
            {
                lock (_splits)
                    _splits[key] = onDisk;
            }
            return onDisk;
        }

        /// <summary>
        /// One driver's split durations on a stage. A success with a null value means RaceNet has no splits for that result.
        /// Splits already held are used without asking RaceNet, see <see cref="SplitsHeld"/>. A result without splits is not
        /// kept, so its ghost is asked for again.
        /// </summary>
        public async Task<RaceNetResult<IReadOnlyList<long>>> GetSplitsAsync(string leaderboardId, string wrcPlayerId,
            CancellationToken cancellationToken = default, CancellationToken? retryUntil = null)
        {
            var held = SplitsHeld(leaderboardId, wrcPlayerId);
            if (held != null)
                return RaceNetResult<IReadOnlyList<long>>.Success(held);

            var path = $"wrc2023Stats/performanceAnalysis/ghost?LeaderboardId={Uri.EscapeDataString(leaderboardId)}" +
                $"&WrcPlayerId={Uri.EscapeDataString(wrcPlayerId)}";
            var json = await GetJsonAsync(path, cancellationToken, retryUntil).ConfigureAwait(false);
            if (!json.IsSuccess)
                return RaceNetResult<IReadOnlyList<long>>.Failed(json.Failure, json.Error!);
            var durations = SplitsResponse.FromJson(json.Value!);
            if (durations != null)
            {
                lock (_splits)
                    _splits[leaderboardId + "/" + wrcPlayerId] = durations;
                _splitsCache?.Save(leaderboardId, wrcPlayerId, durations);
            }
            return RaceNetResult<IReadOnlyList<long>>.Success(durations);
        }

        /// <summary>
        /// A list answered from memory when it was fetched within its lifetime, ten minutes unless given.
        /// <paramref name="fetched"/> runs on each list that came from RaceNet.
        /// </summary>
        private async Task<RaceNetResult<T>> GetListAsync<T>(string path, Func<JObject, T?> parse, CancellationToken cancellationToken,
            CancellationToken? retryUntil, TimeSpan? lifetime = null, Action<T>? fetched = null)
            where T : class
        {
            lock (_lists)
            {
                if (_lists.TryGetValue(path, out var held) && _clock.UtcNow - held.FetchedAt < (lifetime ?? ListLifetime))
                    return RaceNetResult<T>.Success((T)held.Value);
            }

            var result = Read(await GetJsonAsync(path, cancellationToken, retryUntil).ConfigureAwait(false), parse);
            if (result.IsSuccess)
            {
                lock (_lists)
                    _lists[path] = new HeldList(result.Value!, _clock.UtcNow);
                fetched?.Invoke(result.Value!);
            }
            return result;
        }

        private static RaceNetResult<T> Read<T>(RaceNetResult<JObject> json, Func<JObject, T?> parse) where T : class
        {
            if (!json.IsSuccess)
                return RaceNetResult<T>.Failed(json.Failure, json.Error!);
            var value = parse(json.Value!);
            return value == null ? RaceNetResult<T>.Failed(RaceNetFailure.Malformed, Unreadable) : RaceNetResult<T>.Success(value);
        }

        /// <summary>A request, retried with waits of 2, 4, 8, 16, then 30 seconds until <paramref name="retryUntil"/> is cancelled.</summary>
        private async Task<RaceNetResult<JObject>> GetJsonAsync(string path, CancellationToken cancellationToken, CancellationToken? retryUntil)
        {
            var retry = retryUntil ?? new CancellationToken(canceled: true);

            var wait = FirstRetryWait;
            while (true)
            {
                var attempt = await SendSignedInAsync(path, cancellationToken).ConfigureAwait(false);
                if (attempt.Result.IsSuccess || attempt.Result.Failure == RaceNetFailure.SignIn || retry.IsCancellationRequested)
                    return attempt.Result;

                using (var waitEnds = CancellationTokenSource.CreateLinkedTokenSource(retry, cancellationToken))
                {
                    try
                    {
                        await _clock.Delay(wait, waitEnds.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        return attempt.Result;
                    }
                }
                if (retry.IsCancellationRequested)
                    return attempt.Result;
                wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, LongestRetryWait.Ticks));
            }
        }

        /// <summary>One request, plus the one renewal and retry the spec allows when RaceNet refuses the token.</summary>
        private async Task<Attempt> SendSignedInAsync(string path, CancellationToken cancellationToken)
        {
            var token = await AskForTokenAsync(renew: false, cancellationToken).ConfigureAwait(false);
            if (token == null)
                return Attempt.SignIn("Not signed in to RaceNet");

            var attempt = await SendAsync(path, token, cancellationToken).ConfigureAwait(false);
            if (!attempt.Unauthorized)
                return attempt;

            token = await AskForTokenAsync(renew: true, cancellationToken).ConfigureAwait(false);
            if (token == null)
                return Attempt.SignIn("RaceNet sign-in could not be renewed");
            attempt = await SendAsync(path, token, cancellationToken).ConfigureAwait(false);
            return attempt.Unauthorized ? Attempt.SignIn("RaceNet refused the renewed sign-in") : attempt;
        }

        private async Task<string?> AskForTokenAsync(bool renew, CancellationToken cancellationToken)
        {
            try
            {
                var token = renew
                    ? await _tokens.RenewAccessTokenAsync(cancellationToken).ConfigureAwait(false)
                    : await _tokens.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
                return string.IsNullOrEmpty(token) ? null : token;
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                return null;
            }
        }

        private async Task<Attempt> SendAsync(string path, string token, CancellationToken cancellationToken)
        {
            RaceNetResponse response;
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var earliest = _lastStart == DateTimeOffset.MinValue ? _notBefore : Max(_lastStart + Spacing, _notBefore);
                await _clock.Delay(earliest - _clock.UtcNow, cancellationToken).ConfigureAwait(false);
                _lastStart = _clock.UtcNow;
                response = await _transport.GetAsync(path, token, cancellationToken).ConfigureAwait(false);
                if (response.RetryAfter is TimeSpan retryAfter && retryAfter > TimeSpan.Zero)
                    _notBefore = _clock.UtcNow + retryAfter;
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested)
            {
                return Attempt.Failed(RaceNetFailure.Request, "RaceNet could not be reached: " + e.Message);
            }
            finally
            {
                _gate.Release();
            }

            if (response.StatusCode == 429)
                return Attempt.Failed(RaceNetFailure.Request, "RaceNet asked the overlay to slow down");
            if (response.StatusCode == 401)
                return new Attempt(RaceNetResult<JObject>.Failed(RaceNetFailure.SignIn, "RaceNet refused the sign-in"), unauthorized: true);
            if (response.StatusCode < 200 || response.StatusCode > 299)
                return Attempt.Failed(RaceNetFailure.Request, $"RaceNet answered {response.StatusCode}");
            // No content is RaceNet's answer for a board nobody is on. It reads as an empty object.
            if (response.StatusCode == 204)
                return new Attempt(RaceNetResult<JObject>.Success(new JObject()));
            var root = Json.ParseObject(response.Body);
            return root == null
                ? Attempt.Failed(RaceNetFailure.Malformed, Unreadable)
                : new Attempt(RaceNetResult<JObject>.Success(root));
        }

        private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

        private sealed class HeldList
        {
            public HeldList(object value, DateTimeOffset fetchedAt)
            {
                Value = value;
                FetchedAt = fetchedAt;
            }

            public object Value { get; }

            public DateTimeOffset FetchedAt { get; }
        }

        private sealed class Attempt
        {
            public Attempt(RaceNetResult<JObject> result, bool unauthorized = false)
            {
                Result = result;
                Unauthorized = unauthorized;
            }

            public RaceNetResult<JObject> Result { get; }

            /// <summary>RaceNet said the token is invalid.</summary>
            public bool Unauthorized { get; }

            public static Attempt Failed(RaceNetFailure failure, string error) => new Attempt(RaceNetResult<JObject>.Failed(failure, error));

            public static Attempt SignIn(string error) => Failed(RaceNetFailure.SignIn, error);
        }
    }
}
