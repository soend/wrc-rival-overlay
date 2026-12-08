using System;
using System.Threading;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Time;

namespace WrcRivalOverlay.Host
{
    /// <summary>How a run of the sign-in browser ended.</summary>
    public sealed class BrowserOutcome
    {
        private BrowserOutcome(bool signedIn, string? reason)
        {
            SignedIn = signedIn;
            Reason = reason;
        }

        /// <summary>A refresh token from the profile was accepted.</summary>
        public bool SignedIn { get; }

        /// <summary>Why it did not work, or null when the Driver closed the window. Never contains a token.</summary>
        public string? Reason { get; }

        public static BrowserOutcome Done { get; } = new BrowserOutcome(true, null);

        public static BrowserOutcome Closed { get; } = new BrowserOutcome(false, null);

        public static BrowserOutcome Failed(string reason) => new BrowserOutcome(false, reason);
    }

    /// <summary>
    /// The sign-in window and its browser profile, WebView2 in the plugin. It reads the RaceNet refresh cookie from the
    /// profile and offers each one to <c>accept</c>, which renews with it and answers whether RaceNet took it. The
    /// Driver's password stays in the browser.
    /// </summary>
    public interface ISignInBrowser
    {
        /// <summary>Shows EA's sign-in page in the plugin's window and ends when a token is accepted or the window closes.</summary>
        Task<BrowserOutcome> SignInAsync(Func<string, Task<bool>> accept, CancellationToken cancellationToken);

        /// <summary>
        /// Loads the same sign-in page with no window, hoping EA's own session in the profile signs RaceNet in again
        /// without typing. Ends with a failure when EA asks for the password or nothing happens in time.
        /// </summary>
        Task<BrowserOutcome> RenewSilentlyAsync(Func<string, Task<bool>> accept, CancellationToken cancellationToken);

        /// <summary>Deletes the profile's cookies and site data. Returns null on success, otherwise the reason.</summary>
        Task<string?> ClearAsync(CancellationToken cancellationToken);
    }

    /// <summary>
    /// The RaceNet sign-in from start to sign-out: the stored token, the check when SimHub starts, background renewal,
    /// silent renewal through the window's profile when the token has lapsed, the notification when the Driver has to
    /// act, and the settings screen's line. Everything that changes the sign-in runs one at a time.
    /// <para>
    /// One session lasts the whole run of SimHub. SimHub rebuilds the plugin when the game changes, and each
    /// <see cref="OverlayHost"/> it makes attaches to the same session, so the renewal schedule and the account name
    /// survive. The session is also the RaceNet client's <see cref="IAccessTokenProvider"/>: a renewal the client asks
    /// for that fails is handled here like the session's own.
    /// </para>
    /// <para>
    /// While the other host runs the tower, the session is suspended: it renews nothing, asks RaceNet nothing and
    /// offers no buttons. Resuming reloads the stored token, which the other host may have changed.
    /// </para>
    /// <para>Log lines start with <c>Sign-in: </c> and never contain a token.</para>
    /// </summary>
    public sealed class SignInSession : IAccessTokenProvider, IDisposable
    {
        /// <summary>How often the timer looks at the renewal schedule.</summary>
        public static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(1);

        public const string NotificationTitle = "WRC rival tower: sign in to RaceNet";

        /// <summary>The plugin's notification text before the reason.</summary>
        public const string PluginNotificationLead = "Open SimHub, WRC rival tower, and use Sign in to RaceNet.";

        /// <summary>The app's notification text before the reason.</summary>
        public const string AppNotificationLead = "Open WRC rival tower and use Sign in to RaceNet.";

        private readonly RaceNetTokenProvider _tokens;
        private readonly IRaceNetTransport _transport;
        private readonly IClock _clock;
        private readonly Action<string> _log;
        private readonly TokenStore? _store;
        private readonly ISignInBrowser? _browser;
        private readonly Action<string, string>? _notify;
        private readonly string _notificationLead;
        private readonly RenewalSchedule _schedule = new RenewalSchedule();
        private readonly SemaphoreSlim _op = new SemaphoreSlim(1, 1);
        private readonly CancellationTokenSource _disposing = new CancellationTokenSource();
        private readonly object _lineLock = new object();

        // Guards the timer and the start, suspend and resume steps.
        private readonly object _runLock = new object();
        private CancellationTokenSource _browserStop = new CancellationTokenSource();
        private volatile bool _suspended;
        private Task? _suspending;
        private Task? _resuming;

        private volatile SignInPhase _phase = SignInPhase.SignedOut;
        private volatile string _line = SignInText.NotSignedIn;
        private volatile string? _accountName;
        private bool _notified;
        private Timer? _timer;
        private int _started;
        private bool _disposed;

        /// <param name="store">Where the token is kept between runs. Without one it lives in memory only.</param>
        /// <param name="browser">The sign-in window. Without one nobody can sign in, only a stored token is renewed.</param>
        /// <param name="notify">Raises a Windows notification with a title and a text.</param>
        /// <param name="notificationLead">
        /// The notification's text before the reason, which says where to sign in. <see cref="PluginNotificationLead"/>
        /// if null.
        /// </param>
        public SignInSession(RaceNetTokenProvider tokens, IRaceNetTransport transport, IClock clock, Action<string> log,
            TokenStore? store = null, ISignInBrowser? browser = null, Action<string, string>? notify = null,
            string? notificationLead = null)
        {
            _tokens = tokens;
            _transport = transport;
            _clock = clock;
            _log = log;
            _store = store;
            _browser = browser;
            _notify = notify;
            _notificationLead = notificationLead ?? PluginNotificationLead;
            if (tokens.HasRefreshToken)
            {
                _phase = SignInPhase.SignedIn;
                _line = SignInText.Describe(_phase, null);
            }
            _tokens.RefreshTokenRotated += OnRotated;
        }

        /// <summary>Raised with the new line. Can come from any thread.</summary>
        public event Action<string>? LineChanged;

        public string Line => _line;

        public SignInPhase Phase => _phase;

        /// <summary>The account's name from RaceNet, or null.</summary>
        public string? AccountName => _accountName;

        /// <summary>Whether the sign-in window can be used here.</summary>
        public bool HasBrowser => _browser != null;

        /// <summary>Whether the "Sign in to RaceNet" button does anything now. Not while signed in: sign out first to switch accounts.</summary>
        public bool CanSignIn
        {
            get
            {
                var phase = _phase;
                return _browser != null && !_suspended && !IsBusy(phase) && phase != SignInPhase.SignedIn;
            }
        }

        /// <summary>Whether the "Sign out" button does anything now.</summary>
        public bool CanSignOut
        {
            get
            {
                var phase = _phase;
                return !_suspended && !IsBusy(phase) && phase != SignInPhase.SignedOut;
            }
        }

        public RenewalSchedule Schedule => _schedule;

        /// <summary>Whether the session is suspended while the other host runs the tower.</summary>
        public bool IsSuspended => _suspended;

        /// <summary>
        /// Starts the check and the renewal timer, once per session. The check runs in the background. Later calls, from
        /// the hosts SimHub makes after a game change, do nothing. On a suspended session the check and the timer wait
        /// for <see cref="ResumeAsync"/>.
        /// </summary>
        public void Start()
        {
            if (Interlocked.Exchange(ref _started, 1) == 1)
                return;
            lock (_runLock)
            {
                if (!_suspended)
                    Run();
            }
        }

        /// <summary>
        /// Hands the sign-in over to the other host: stops the renewal timer, closes an open sign-in window or silent
        /// renewal, lets a renewal under way finish, then saves the token. Nothing renews or calls RaceNet until
        /// <see cref="ResumeAsync"/>. Suspending a suspended session does nothing, so it never saves over a token the
        /// other host stored since.
        /// </summary>
        public Task SuspendAsync()
        {
            lock (_runLock)
            {
                // A resume under way finishes first, so the session never ends up resumed after this call.
                if (_resuming != null)
                    return _resuming.ContinueWith(_ => SuspendAsync(), CancellationToken.None,
                        TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
                if (_suspending != null)
                    return _suspending;
                _suspended = true;
                _timer?.Dispose();
                _timer = null;
                _browserStop.Cancel();
                _suspending = FinishSuspendingAsync();
                return _suspending;
            }
        }

        /// <summary>
        /// Takes the sign-in back from the other host. Reloads the stored token whatever is in memory, because the
        /// other host may have renewed it, signed out or signed in as someone else. With no stored token the session
        /// forgets its tokens and the account name. Then, if the session was started, the timer and the check at start
        /// run again, the check in the background. Does nothing on a session that is not suspended. A second call while
        /// one is under way waits for that one.
        /// </summary>
        public Task ResumeAsync()
        {
            Task? suspending;
            TaskCompletionSource<bool> done;
            lock (_runLock)
            {
                if (_resuming != null)
                    return _resuming;
                suspending = _suspending;
                if (suspending == null)
                    return Task.CompletedTask;
                done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _resuming = done.Task;
            }
            _ = ResumeCoreAsync(suspending, done);
            return done.Task;
        }

        private async Task ResumeCoreAsync(Task suspending, TaskCompletionSource<bool> done)
        {
            try
            {
                await suspending.ConfigureAwait(false);
                bool signedOut;
                await _op.WaitAsync().ConfigureAwait(false);
                try
                {
                    signedOut = ReloadStored();
                }
                finally
                {
                    _tokens.Unhold();
                    _op.Release();
                }
                lock (_runLock)
                {
                    _browserStop.Dispose();
                    _browserStop = new CancellationTokenSource();
                    _suspending = null;
                    _suspended = false;
                }
                // Only now, so a handler that reads CanSignIn finds the session no longer suspended.
                if (signedOut)
                    Enter(SignInPhase.SignedOut);
                lock (_runLock)
                {
                    _resuming = null;
                    if (_started == 1 && !_disposed && !_suspended)
                        Run();
                }
                _log("Sign-in: resumed.");
                done.TrySetResult(true);
            }
            catch (Exception e)
            {
                lock (_runLock)
                    _resuming = null;
                done.TrySetException(e);
            }
        }

        /// <summary>For the RaceNet client: the access token held, or a renewal. A failed renewal is handled in the background.</summary>
        public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) =>
            _suspended ? null : Reported(await _tokens.GetAsync(cancellationToken).ConfigureAwait(false));

        /// <summary>For the RaceNet client after RaceNet refused a token. A failed renewal is handled in the background.</summary>
        public async Task<string?> RenewAccessTokenAsync(CancellationToken cancellationToken) =>
            _suspended ? null : Reported(await _tokens.RenewAsync(cancellationToken).ConfigureAwait(false));

        /// <summary>
        /// Loads the stored token unless one is already in memory, then renews with it once. A refused token goes on to
        /// silent renewal and, failing that, to "Sign in again" and a notification.
        /// </summary>
        public Task CheckAtStartAsync() => Exclusive("the check at start", async cancel =>
        {
            if (!_tokens.HasRefreshToken && _store != null)
            {
                var stored = _store.Load();
                if (stored.Problem != null)
                    _log("Sign-in: " + stored.Problem + ". Sign in again.");
                if (stored.RefreshToken != null)
                {
                    _tokens.SetRefreshToken(stored.RefreshToken);
                    _log("Sign-in: loaded the stored sign-in, saved " + When(stored.SavedAt) + ", token expires "
                         + When(RefreshTokenExpiry.Of(stored.RefreshToken)) + ".");
                }
                else if (stored.Problem == null)
                {
                    _log("Sign-in: no stored sign-in in " + _store.FilePath + ".");
                }
            }
            if (!_tokens.HasRefreshToken)
            {
                Enter(SignInPhase.SignedOut);
                return;
            }
            Enter(SignInPhase.Checking);
            var renewal = await _tokens.RenewAsync(cancel).ConfigureAwait(false);
            if (renewal.AccessToken != null)
            {
                await FinishSignInAsync(renewal.AccessToken, "the check at start", cancel).ConfigureAwait(false);
                return;
            }
            await HandleFailureAsync(renewal, silent: true, cancel).ConfigureAwait(false);
        });

        /// <summary>Runs a renewal when one is due. The timer calls it every minute; tests call it directly.</summary>
        public Task TickAsync()
        {
            if (_disposed || _suspended || !_schedule.IsDue(_clock.UtcNow) || (_phase != SignInPhase.SignedIn && _phase != SignInPhase.Retrying))
                return Task.CompletedTask;
            return Exclusive("the background renewal", async cancel =>
            {
                // Something else may have changed the sign-in while this waited.
                if (!_schedule.IsDue(_clock.UtcNow) || (_phase != SignInPhase.SignedIn && _phase != SignInPhase.Retrying))
                    return;
                var renewal = await _tokens.RenewAsync(cancel).ConfigureAwait(false);
                if (renewal.AccessToken == null)
                {
                    await HandleFailureAsync(renewal, silent: true, cancel).ConfigureAwait(false);
                    return;
                }
                var expires = RefreshTokenExpiry.Of(_tokens.CurrentRefreshToken);
                _schedule.Renewed(_clock.UtcNow, expires);
                _log("Sign-in: renewed in the background. Token expires " + When(expires) + ", next renewal " + When(_schedule.NextAt) + ".");
                Enter(SignInPhase.SignedIn);
            });
        }

        /// <summary>Opens the sign-in window and waits until it has signed in or was closed.</summary>
        public async Task<string> SignInWithWindowAsync(CancellationToken cancellationToken = default)
        {
            if (_browser == null)
                return "The sign-in window is not available.";
            string? failure = null;
            await Exclusive("the sign-in window", async cancel =>
            {
                var before = Snapshot();
                Enter(SignInPhase.WaitingForWindow);
                _log("Sign-in: opening the sign-in window.");
                var outcome = await RunBrowserAsync((b, c) => b.SignInAsync(AcceptAsync, c), cancel).ConfigureAwait(false);
                if (outcome.SignedIn)
                {
                    _log("Sign-in: signed in through the window.");
                    await FinishSignInAsync(null, "the sign-in window", cancel).ConfigureAwait(false);
                    return;
                }
                _log(outcome.Reason == null ? "Sign-in: the sign-in window was closed before RaceNet signed in." : "Sign-in: the sign-in window failed: " + outcome.Reason + ".");
                Restore(before);
                failure = outcome.Reason;
            }, cancellationToken).ConfigureAwait(false);
            if (failure == null)
                return _line;
            var line = "The sign-in window did not work: " + failure.TrimEnd('.') + "."
                       + (_phase == SignInPhase.SignedIn ? " The current sign-in is kept." : "");
            SetLine(line);
            return line;
        }

        /// <summary>
        /// Signs out at RaceNet, forgets the token, deletes the stored one and clears the window's cookies. The local
        /// steps run even when RaceNet could not be told.
        /// </summary>
        public async Task<string> SignOutAsync(CancellationToken cancellationToken = default)
        {
            string? problem = null;
            await Exclusive("the sign-out", async cancel =>
            {
                var untold = await _tokens.SignOutAsync(cancel).ConfigureAwait(false);
                if (untold != null)
                    problem = "the old token works until it runs out, because " + untold;
                _schedule.Stop();
                _accountName = null;
                try
                {
                    if (_store != null && _store.Delete())
                        _log("Sign-in: deleted the stored sign-in.");
                }
                catch (Exception e)
                {
                    problem = (problem == null ? "" : problem + ", and ") + "the stored sign-in could not be deleted (" + e.GetType().Name + ")";
                }
                if (_browser != null)
                {
                    string? cleared;
                    try
                    {
                        cleared = await _browser.ClearAsync(cancel).ConfigureAwait(false);
                    }
                    catch (Exception e) when (!(e is OperationCanceledException && cancel.IsCancellationRequested))
                    {
                        cleared = e.GetType().Name + ": " + e.Message;
                    }
                    if (cleared != null)
                        problem = (problem == null ? "" : problem + ", and ") + "the sign-in window's cookies could not be cleared: " + cleared;
                    else
                        _log("Sign-in: cleared the sign-in window's cookies.");
                }
                _log("Sign-in: signed out" + (problem == null ? "." : ", but " + problem + "."));
                Enter(SignInPhase.SignedOut, problem == null ? null : "Signed out, but " + problem);
            }, cancellationToken).ConfigureAwait(false);
            return _line;
        }

        public void Dispose()
        {
            lock (_runLock)
            {
                if (_disposed)
                    return;
                _disposed = true;
                _timer?.Dispose();
            }
            _disposing.Cancel();
            _tokens.RefreshTokenRotated -= OnRotated;
        }

        /// <summary>Starts the renewal timer and the check at start. Called under the run lock.</summary>
        private void Run()
        {
            _timer?.Dispose();
            _timer = new Timer(_ => _ = TickAsync(), null, TickInterval, TickInterval);
            _ = CheckAtStartAsync();
        }

        private async Task FinishSuspendingAsync()
        {
            // A renewal under way finishes first, the session's own or one the RaceNet client asked for, so the
            // token saved is the newest.
            await _op.WaitAsync().ConfigureAwait(false);
            try
            {
                await _tokens.HoldAsync().ConfigureAwait(false);
                var token = _tokens.CurrentRefreshToken;
                if (token != null)
                    OnRotated(token);
            }
            finally
            {
                _op.Release();
            }
            _log("Sign-in: suspended.");
        }

        /// <summary>
        /// Loads the stored token in place of the one in memory, after the other host had the sign-in. Returns true when
        /// there is none, so the session is signed out. The caller enters that phase once the suspension is over.
        /// </summary>
        private bool ReloadStored()
        {
            if (_store == null)
                return false;
            var stored = _store.Load();
            if (stored.Problem != null)
                _log("Sign-in: " + stored.Problem + ".");
            if (stored.RefreshToken == null)
            {
                _tokens.SetRefreshToken(null);
                _accountName = null;
                _schedule.Stop();
                _log("Sign-in: no stored sign-in after the hand-over. Signed out.");
                return true;
            }
            // Another token may be another account. The check at start looks the name up again.
            if (stored.RefreshToken != _tokens.CurrentRefreshToken)
                _accountName = null;
            _tokens.SetRefreshToken(stored.RefreshToken);
            _log("Sign-in: loaded the stored sign-in again, saved " + When(stored.SavedAt) + ".");
            return false;
        }

        private async Task HandleFailureAsync(Renewal renewal, bool silent, CancellationToken cancel)
        {
            var reason = renewal.Error ?? "RaceNet did not accept the token";
            switch (renewal.Failure)
            {
                case RenewalFailure.NoToken:
                    _schedule.Stop();
                    Enter(SignInPhase.SignedOut);
                    return;
                case RenewalFailure.Unreachable:
                case RenewalFailure.BadAnswer:
                    var wait = _schedule.Failed(_clock.UtcNow);
                    _log("Sign-in: renewal failed, " + reason + ". Retrying in " + (int)wait.TotalMinutes + " min.");
                    Enter(SignInPhase.Retrying, reason, wait);
                    return;
            }
            _schedule.Stop();
            // Whether the expiry is still ahead tells a lapsed token from one that was replaced elsewhere.
            _log("Sign-in: RaceNet refused the token (" + reason + "). Its expiry reads " + When(RefreshTokenExpiry.Of(_tokens.CurrentRefreshToken)) + ".");
            if (silent && _browser != null)
            {
                Enter(SignInPhase.RenewingSilently);
                _log("Sign-in: silent renewal started.");
                var outcome = await RunBrowserAsync((b, c) => b.RenewSilentlyAsync(AcceptAsync, c), cancel).ConfigureAwait(false);
                if (outcome.SignedIn)
                {
                    _log("Sign-in: silent renewal worked.");
                    await FinishSignInAsync(null, "silent renewal", cancel).ConfigureAwait(false);
                    return;
                }
                _log("Sign-in: silent renewal failed: " + (outcome.Reason ?? (_suspended ? "stopped for the hand-over" : "no reason given")) + ".");
            }
            Enter(SignInPhase.NeedsSignIn, reason);
        }

        /// <summary>Offered each refresh cookie the window's profile shows. True when RaceNet took it.</summary>
        private async Task<bool> AcceptAsync(string candidate)
        {
            var failure = await _tokens.TryAdoptAsync(candidate, _disposing.Token).ConfigureAwait(false);
            _log(failure == null
                ? "Sign-in: RaceNet accepted the token from the sign-in window, which expires " + When(RefreshTokenExpiry.Of(_tokens.CurrentRefreshToken)) + "."
                : "Sign-in: RaceNet refused a token from the sign-in window: " + failure + ".");
            return failure == null;
        }

        /// <summary>Runs the window or silent renewal. Suspending closes it, which counts as the Driver closing it.</summary>
        private async Task<BrowserOutcome> RunBrowserAsync(Func<ISignInBrowser, CancellationToken, Task<BrowserOutcome>> run,
            CancellationToken cancel)
        {
            CancellationToken stop;
            lock (_runLock)
                stop = _browserStop.Token;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, stop);
            try
            {
                return await run(_browser!, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_disposing.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested && !cancel.IsCancellationRequested)
            {
                return BrowserOutcome.Closed;
            }
            catch (Exception e)
            {
                return BrowserOutcome.Failed(e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>After a good renewal: the account name if it is not known yet, the schedule and the line.</summary>
        private async Task FinishSignInAsync(string? access, string how, CancellationToken cancel)
        {
            access ??= (await _tokens.GetAsync(cancel).ConfigureAwait(false)).AccessToken;
            if (access != null && _accountName == null)
                _accountName = await LookUpNameAsync(access, cancel).ConfigureAwait(false);
            var expires = RefreshTokenExpiry.Of(_tokens.CurrentRefreshToken);
            _schedule.Renewed(_clock.UtcNow, expires);
            _log("Sign-in: signed in after " + how + (_accountName == null ? ", no account name" : "") + ". Token expires "
                 + When(expires) + ", next renewal " + When(_schedule.NextAt) + ".");
            Enter(SignInPhase.SignedIn);
        }

        private async Task<string?> LookUpNameAsync(string access, CancellationToken cancel)
        {
            try
            {
                // One call outside the client's queue, once per sign-in.
                var response = await _transport.GetAsync(Host.AccountName.Path, access, cancel).ConfigureAwait(false);
                if (response.StatusCode >= 200 && response.StatusCode < 300)
                    return Host.AccountName.From(response.Body);
                _log("Sign-in: RaceNet answered " + response.StatusCode + " to the account name lookup.");
            }
            catch (Exception e) when (!(e is OperationCanceledException && cancel.IsCancellationRequested))
            {
                _log("Sign-in: looking up the RaceNet account name failed: " + e.GetType().Name);
            }
            return null;
        }

        private void OnRotated(string token)
        {
            if (_store == null)
                return;
            try
            {
                _store.Save(token, _clock.UtcNow);
            }
            catch (Exception e)
            {
                _log("Sign-in: saving the sign-in failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>The client's view of a renewal: the token. A failure goes on to <see cref="HandleFailureAsync"/> in the background.</summary>
        private string? Reported(Renewal renewal)
        {
            if (renewal.Failure != RenewalFailure.None)
                OnClientRenewalFailed(renewal);
            return renewal.AccessToken;
        }

        /// <summary>
        /// A renewal the RaceNet client asked for failed, for instance on a 401 during a stage. The session's own
        /// renewals handle their failures themselves.
        /// </summary>
        private void OnClientRenewalFailed(Renewal renewal)
        {
            if (_disposed)
                return;
            _ = Exclusive("a failed renewal", async cancel =>
            {
                // Whatever ran before this may have signed in again, or already asked for a new sign-in.
                if (_tokens.HoldsAccessToken || _phase == SignInPhase.NeedsSignIn)
                    return;
                await HandleFailureAsync(renewal, silent: true, cancel).ConfigureAwait(false);
            });
        }

        private async Task Exclusive(string what, Func<CancellationToken, Task> run, CancellationToken cancellationToken = default)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposing.Token);
            try
            {
                await _op.WaitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (_suspended)
            {
                // Waited behind the work a suspension let finish. The other host has the sign-in now.
                _op.Release();
                return;
            }
            try
            {
                await run(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                _log("Sign-in: " + what + " failed: " + e);
            }
            finally
            {
                _op.Release();
            }
        }

        private static bool IsBusy(SignInPhase phase) =>
            phase == SignInPhase.Checking || phase == SignInPhase.WaitingForWindow || phase == SignInPhase.RenewingSilently;

        private (SignInPhase Phase, string Line) Snapshot()
        {
            lock (_lineLock)
                return (_phase, _line);
        }

        private void Restore((SignInPhase Phase, string Line) before)
        {
            lock (_lineLock)
                _phase = before.Phase;
            SetLine(before.Line);
        }

        private void Enter(SignInPhase phase, string? reason = null, TimeSpan? retryIn = null)
        {
            bool notify;
            lock (_lineLock)
            {
                _phase = phase;
                // One notification per spell of being signed out by RaceNet, not one per failed try.
                // A suspended session leaves the Driver to the host in charge.
                notify = phase == SignInPhase.NeedsSignIn && !_notified && !_suspended;
                if (notify)
                    _notified = true;
                else if (phase == SignInPhase.SignedIn || phase == SignInPhase.SignedOut)
                    _notified = false;
            }
            SetLine(SignInText.Describe(phase, _accountName, reason, retryIn));
            if (notify && _notify != null)
            {
                _log("Sign-in: needs the Driver: " + reason + ". Raising a Windows notification.");
                try
                {
                    _notify(NotificationTitle, _notificationLead + " " + (reason ?? "").TrimEnd('.') + ".");
                }
                catch (Exception e)
                {
                    _log("Sign-in: the Windows notification failed: " + e.GetType().Name + ": " + e.Message);
                }
            }
        }

        private void SetLine(string line)
        {
            lock (_lineLock)
            {
                if (line == _line)
                    return;
                _line = line;
                LineChanged?.Invoke(line);
            }
        }

        private static string When(DateTimeOffset? time) =>
            time == null ? "at an unknown time" : time.Value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture);
    }
}
