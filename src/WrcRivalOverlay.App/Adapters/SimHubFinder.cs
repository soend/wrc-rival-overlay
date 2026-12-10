using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using Microsoft.Win32;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.App
{
    /// <summary>
    /// Finds SimHub's folder as <c>tools/install-from-source.ps1</c> does: the uninstall entries in the registry, then the
    /// two Program Files folders. <see cref="SimHubFolders"/> decides the order. This reads the registry and looks for
    /// <c>SimHubWPF.exe</c> in each place.
    /// </summary>
    internal sealed class SimHubFinder : ISimHubFinder
    {
        private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        private const string Uninstall32Key = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

        public string? FindFolder()
        {
            var entries = new List<UninstallEntry>();
            Read(Registry.LocalMachine, Uninstall32Key, entries);
            Read(Registry.LocalMachine, UninstallKey, entries);
            Read(Registry.CurrentUser, UninstallKey, entries);
            var candidates = SimHubFolders.Candidates(Environment.GetEnvironmentVariable("SIMHUB_INSTALL_PATH"), entries,
                Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles"));
            foreach (var candidate in candidates)
            {
                try
                {
                    if (File.Exists(Path.Combine(candidate, SimHubFolders.ProgramFile)))
                        return Path.GetFullPath(candidate);
                }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is IOException
                                          || e is SecurityException || e is UnauthorizedAccessException)
                {
                    // A damaged path in an uninstall entry. Try the next place.
                }
            }
            return null;
        }

        private static void Read(RegistryKey hive, string path, List<UninstallEntry> entries)
        {
            try
            {
                using (var key = hive.OpenSubKey(path))
                {
                    if (key == null)
                        return;
                    foreach (var name in key.GetSubKeyNames())
                    {
                        try
                        {
                            using (var entry = key.OpenSubKey(name))
                            {
                                if (entry == null)
                                    continue;
                                entries.Add(new UninstallEntry(entry.GetValue("DisplayName") as string,
                                    entry.GetValue("InstallLocation") as string, entry.GetValue("DisplayIcon") as string));
                            }
                        }
                        catch (Exception e) when (e is SecurityException || e is UnauthorizedAccessException || e is IOException)
                        {
                            // Some programs lock their own entry. The entries after it still count.
                        }
                    }
                }
            }
            catch (Exception e) when (e is SecurityException || e is UnauthorizedAccessException || e is IOException)
            {
                // This part of the registry cannot be read. The other places still count.
            }
        }
    }
}
