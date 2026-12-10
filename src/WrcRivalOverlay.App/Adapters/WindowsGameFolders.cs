using System;
using System.Runtime.InteropServices;
using System.Threading;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// The game's folders on Windows. The Documents folder comes from Windows' own list of known folders, so a Documents
    /// folder moved to OneDrive or another drive is found where it is now. Asked again each time, so a move while the app
    /// runs is followed.
    /// </summary>
    internal sealed class WindowsGameFolders : IGameFolders
    {
        // FOLDERID_Documents.
        private static readonly Guid DocumentsId = new Guid("FDD39AD0-238F-46AF-ADB4-6C85480369C7");

        private readonly Action<string> _log;
        private int _fallbackLogged;

        public WindowsGameFolders(Action<string> log)
        {
            _log = log;
        }

        public string TelemetryFolder => GameFolders.TelemetryFolderIn(DocumentsFolder());

        private string DocumentsFolder()
        {
            var path = IntPtr.Zero;
            string? problem;
            try
            {
                var result = SHGetKnownFolderPath(DocumentsId, 0, IntPtr.Zero, out path);
                if (result == 0 && path != IntPtr.Zero)
                {
                    var folder = Marshal.PtrToStringUni(path);
                    if (!string.IsNullOrEmpty(folder))
                        return folder!;
                }
                problem = "Windows answered 0x" + result.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
            {
                problem = e.GetType().Name;
            }
            finally
            {
                if (path != IntPtr.Zero)
                    Marshal.FreeCoTaskMem(path);
            }
            if (Interlocked.Exchange(ref _fallbackLogged, 1) == 0)
                _log("Game folders: could not ask Windows for the Documents folder (" + problem + "). Using .NET's answer instead.");
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);
    }
}
