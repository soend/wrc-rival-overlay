using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// Looks for a program by its name in Windows' process list. Listing processes opens none of them, so this works for
    /// a game that runs elevated or under its anti-cheat. When Windows cannot list them, the game counts as not running
    /// and the log says so once.
    /// </summary>
    internal sealed class ProcessCheck : IProcessCheck
    {
        private readonly Action<string> _log;
        private int _failureLogged;

        public ProcessCheck(Action<string> log)
        {
            _log = log;
        }

        public bool IsRunning(string processName)
        {
            Process[] found;
            try
            {
                found = Process.GetProcessesByName(processName);
            }
            catch (Exception e) when (e is Win32Exception || e is InvalidOperationException)
            {
                if (Interlocked.Exchange(ref _failureLogged, 1) == 0)
                    _log("Game check: Windows could not list its programs, so the game counts as not running: "
                         + e.GetType().Name + ": " + e.Message);
                return false;
            }
            foreach (var process in found)
                process.Dispose();
            return found.Length > 0;
        }
    }
}
