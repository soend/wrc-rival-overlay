using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>One program's entry under Windows' uninstall keys in the registry, as far as finding SimHub needs it.</summary>
    public sealed class UninstallEntry
    {
        public UninstallEntry(string? displayName, string? installLocation, string? displayIcon)
        {
            DisplayName = displayName;
            InstallLocation = installLocation;
            DisplayIcon = displayIcon;
        }

        public string? DisplayName { get; }

        public string? InstallLocation { get; }

        /// <summary>The program's icon, usually its exe with an icon number after a comma.</summary>
        public string? DisplayIcon { get; }
    }

    /// <summary>
    /// The folders SimHub may be installed in, in the order <c>tools/install-from-source.ps1</c> tries them: the
    /// <c>SIMHUB_INSTALL_PATH</c> environment variable, then each uninstall entry named SimHub, then SimHub in the two
    /// Program Files folders. The folder that holds <see cref="ProgramFile"/> is SimHub's. Windows paths are taken
    /// apart by hand, so this works the same on the Linux test machine.
    /// </summary>
    public static class SimHubFolders
    {
        /// <summary>The file that marks SimHub's folder.</summary>
        public const string ProgramFile = "SimHubWPF.exe";

        private static readonly Regex IconNumber = new Regex(@",\d+$", RegexOptions.CultureInvariant);

        /// <param name="environmentPath">The <c>SIMHUB_INSTALL_PATH</c> environment variable.</param>
        /// <param name="entries">The uninstall entries from the 32-bit and 64-bit machine keys and the user's key.</param>
        public static IReadOnlyList<string> Candidates(string? environmentPath, IEnumerable<UninstallEntry> entries,
            string? programFilesX86, string? programFiles)
        {
            var candidates = new List<string>();
            Add(candidates, environmentPath);
            foreach (var entry in entries)
            {
                if (entry.DisplayName == null || !entry.DisplayName.StartsWith("SimHub", StringComparison.OrdinalIgnoreCase))
                    continue;
                Add(candidates, entry.InstallLocation?.Trim('"'));
                if (!string.IsNullOrWhiteSpace(entry.DisplayIcon))
                    Add(candidates, FolderOf(IconNumber.Replace(entry.DisplayIcon!, "").Trim('"')));
            }
            foreach (var root in new[] { programFilesX86, programFiles })
            {
                if (!string.IsNullOrWhiteSpace(root))
                    Add(candidates, root!.TrimEnd('\\', '/') + @"\SimHub");
            }
            return candidates;
        }

        private static void Add(List<string> candidates, string? folder)
        {
            if (!string.IsNullOrWhiteSpace(folder))
                candidates.Add(folder!);
        }

        private static string? FolderOf(string path)
        {
            var cut = Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/'));
            return cut > 0 ? path.Substring(0, cut) : null;
        }
    }
}
