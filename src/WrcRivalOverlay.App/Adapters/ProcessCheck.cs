using System.Diagnostics;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// Looks for a program by its name in Windows' process list. Listing processes opens none of them, so this works for
    /// a game that runs elevated or under its anti-cheat.
    /// </summary>
    internal sealed class ProcessCheck : IProcessCheck
    {
        public bool IsRunning(string processName)
        {
            var found = Process.GetProcessesByName(processName);
            foreach (var process in found)
                process.Dispose();
            return found.Length > 0;
        }
    }
}
