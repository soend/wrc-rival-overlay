using System;
using System.Globalization;
using System.IO;

namespace RivalTowerProbe
{
    /// <summary>The report file. Both this plugin and the Rust library append to it, a line at a time.</summary>
    internal static class ProbeLog
    {
        private static readonly object Gate = new object();

        public static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RivalTowerProbe");

        public static readonly string File = Path.Combine(Folder, "probe.log");

        public static event Action<string>? Written;

        public static void Write(string line)
        {
            var stamped = DateTime.UtcNow.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "Z plugin " + Scrub(line);
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Folder);
                    System.IO.File.AppendAllText(File, stamped + Environment.NewLine);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                stamped += " (not written to the file: " + e.Message + ")";
            }
            try { SimHub.Logging.Current.Info("Rust probe: " + line); } catch (Exception) { }
            Written?.Invoke(stamped);
        }

        /// <summary>Takes the Windows user name out of a line, so the report can be posted in public.</summary>
        public static string Scrub(string line)
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (profile.Length > 0)
                line = Replace(line, profile, "%USERPROFILE%");
            var user = Environment.UserName;
            if (user.Length > 2)
                line = Replace(line, user, "%USERNAME%");
            var machine = Environment.MachineName;
            if (machine.Length > 2)
                line = Replace(line, machine, "%COMPUTERNAME%");
            return line;
        }

        private static string Replace(string text, string find, string with)
        {
            int at;
            var from = 0;
            while ((at = text.IndexOf(find, from, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                text = text.Substring(0, at) + with + text.Substring(at + find.Length);
                from = at + with.Length;
            }
            return text;
        }
    }
}
