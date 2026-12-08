using System;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.Windows
{
    /// <summary>
    /// Makes the app's named Windows events. Each one gives the current Windows user full control, so an elevated
    /// SimHub and an app that is not elevated, or the other way round, can open each other's.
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
                // It exists, made by a copy this user may not open. That copy holds it.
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
    /// The signal a second copy of the app sets, so the first copy comes to the front without window messages, which
    /// Windows can block between an elevated and a non-elevated program.
    /// </summary>
    internal sealed class AppWakeSignal : IDisposable
    {
        private readonly EventWaitHandle _handle;
        private readonly RegisteredWaitHandle _wait;

        /// <summary>The first copy listens. <paramref name="woken"/> runs on a thread pool thread each time a second copy starts.</summary>
        public AppWakeSignal(Action woken)
        {
            _handle = NamedSignal.Create(AppSignals.WakeName, EventResetMode.AutoReset, out _);
            _wait = ThreadPool.RegisterWaitForSingleObject(_handle, (state, timedOut) => woken(), null, Timeout.Infinite, false);
        }

        /// <summary>A second copy wakes the first. False when no copy listens.</summary>
        public static bool Wake()
        {
            if (!EventWaitHandle.TryOpenExisting(AppSignals.WakeName, EventWaitHandleRights.Modify, out var handle))
                return false;
            using (handle)
                return handle.Set();
        }

        public void Dispose()
        {
            _wait.Unregister(null);
            _handle.Dispose();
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
                // The signal exists but this user may not open it. It still means the app runs.
                return true;
            }
            handle.Dispose();
            return true;
        }
    }
}
