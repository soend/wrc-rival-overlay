using System;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.Windows
{
    /// <summary>
    /// Makes the app's named Windows events. Each one gives the current Windows user full control. That lets an
    /// elevated SimHub look for an app that is not elevated, and the other way round: looking needs only the right to
    /// wait on the event.
    /// <para>
    /// The events carry no integrity label of their own, so Windows labels an event made by an elevated program with
    /// its high integrity and refuses changes from a program that is not elevated. Such a program cannot set the event
    /// or open it to change it, so it gets <see cref="UnauthorizedAccessException"/>. Every caller here catches that.
    /// </para>
    /// </summary>
    internal static class NamedSignal
    {
        /// <summary>Creates the event, or opens it when it exists. <paramref name="createdNew"/> says which.</summary>
        public static EventWaitHandle Create(string name, EventResetMode mode, out bool createdNew)
        {
            var security = new EventWaitHandleSecurity();
            SecurityIdentifier user;
            using (var identity = WindowsIdentity.GetCurrent())
                user = identity.User ?? throw new InvalidOperationException("The current Windows user has no security identifier.");
            security.AddAccessRule(new EventWaitHandleAccessRule(user, EventWaitHandleRights.FullControl, AccessControlType.Allow));
            return new EventWaitHandle(false, mode, name, out createdNew, security);
        }
    }

    /// <summary>
    /// The signal the app holds for as long as it runs. Windows drops it when the app exits or crashes, which tells the
    /// plugin it may take the tower back.
    /// </summary>
    internal sealed class AppRunningSignal : IDisposable
    {
        private readonly EventWaitHandle _handle;

        private AppRunningSignal(EventWaitHandle handle)
        {
            _handle = handle;
        }

        /// <summary>Takes the signal. Null when another copy of the app holds it already.</summary>
        public static AppRunningSignal? TryHold()
        {
            EventWaitHandle handle;
            bool createdNew;
            try
            {
                handle = NamedSignal.Create(AppSignals.RunningName, EventResetMode.ManualReset, out createdNew);
            }
            catch (UnauthorizedAccessException)
            {
                // It exists, made by an elevated copy, and this copy is not elevated. That copy holds it.
                return null;
            }
            if (createdNew)
                return new AppRunningSignal(handle);
            handle.Dispose();
            return null;
        }

        /// <summary>Drops the signal. The app does this last on exit, after the tower is handed over.</summary>
        public void Dispose() => _handle.Dispose();
    }

    /// <summary>
    /// The signal a second copy of the app sets, so the first copy comes to the front without window messages. It works
    /// when both copies run at the same level, and from an elevated second copy to a first copy that is not elevated.
    /// A second copy that is not elevated cannot wake an elevated first copy: <see cref="Wake"/> returns false.
    /// </summary>
    internal sealed class AppWakeSignal : IDisposable
    {
        // Set while this thread runs a woken callback, so Dispose called from inside one does not wait for itself.
        [ThreadStatic]
        private static bool s_inCallback;

        private readonly EventWaitHandle _handle;
        private readonly RegisteredWaitHandle _wait;
        private readonly Action _woken;
        private int _disposed;

        /// <summary>
        /// The first copy listens. <paramref name="woken"/> runs on a thread pool thread each time a second copy starts.
        /// It must return quickly and must not wait for the thread that disposes this, so it should hand its work to a
        /// dispatcher with <c>BeginInvoke</c>.
        /// </summary>
        public AppWakeSignal(Action woken)
        {
            _woken = woken;
            _handle = NamedSignal.Create(AppSignals.WakeName, EventResetMode.AutoReset, out _);
            _wait = ThreadPool.RegisterWaitForSingleObject(_handle, OnSignalled, null, Timeout.Infinite, false);
        }

        /// <summary>
        /// A second copy wakes the first. False when no copy listens, or when this copy may not set the first copy's
        /// signal because the first copy is elevated and this one is not.
        /// </summary>
        public static bool Wake()
        {
            EventWaitHandle handle;
            try
            {
                if (!EventWaitHandle.TryOpenExisting(AppSignals.WakeName, EventWaitHandleRights.Modify, out handle))
                    return false;
            }
            catch (UnauthorizedAccessException)
            {
                // Windows refuses the right to set it, which is the right Set needs, so the refusal comes here.
                return false;
            }
            using (handle)
                return handle.Set();
        }

        /// <summary>
        /// Stops listening. Once this returns, <c>woken</c> is not running and does not run again, except when this is
        /// called from inside <c>woken</c> itself, where only later calls are stopped.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
                return;
            if (s_inCallback)
            {
                _wait.Unregister(null);
                _handle.Dispose();
                return;
            }
            // Windows sets done only after a callback under way has returned.
            using (var done = new ManualResetEvent(false))
            {
                if (_wait.Unregister(done))
                    done.WaitOne();
            }
            _handle.Dispose();
        }

        private void OnSignalled(object? state, bool timedOut)
        {
            if (Volatile.Read(ref _disposed) == 1)
                return;
            s_inCallback = true;
            try
            {
                _woken();
            }
            finally
            {
                s_inCallback = false;
            }
        }
    }

    /// <summary>The plugin's look for the app: whether the app's running signal exists. Looking never creates it.</summary>
    internal sealed class WindowsAppSignal : IAppSignal
    {
        public bool AppIsRunning()
        {
            EventWaitHandle handle;
            try
            {
                if (!EventWaitHandle.TryOpenExisting(AppSignals.RunningName, EventWaitHandleRights.Synchronize, out handle))
                    return false;
            }
            catch (UnauthorizedAccessException)
            {
                // The signal exists but this program may not open it. It still means the app runs. Waiting rights are
                // not refused across elevation, so this is not expected, but the answer is the same either way.
                return true;
            }
            handle.Dispose();
            return true;
        }
    }
}
