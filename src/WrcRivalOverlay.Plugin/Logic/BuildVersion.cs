using System.Linq;
using System.Reflection;

namespace WrcRivalOverlay.Plugin.Logic
{
    /// <summary>
    /// The installed version: the git commit the plugin was built from, and for a release build its tag, both stamped
    /// by the project file.
    /// </summary>
    public static class BuildVersion
    {
        public const string MetadataKey = "GitCommit";

        public const string ReleaseKey = "ReleaseVersion";

        /// <summary>
        /// Such as <c>3b7148bc04de</c>, with <c>+changes</c> when the build had uncommitted changes, or <c>unknown</c>
        /// when it was built without git.
        /// </summary>
        public static string Of(Assembly assembly)
        {
            var commit = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == MetadataKey)?.Value;
            return string.IsNullOrWhiteSpace(commit) ? "unknown" : commit!;
        }

        /// <summary>The release tag, such as <c>v1.0.2</c>, or null for a build from source.</summary>
        public static string? ReleaseOf(Assembly assembly)
        {
            var tag = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == ReleaseKey)?.Value;
            return string.IsNullOrWhiteSpace(tag) ? null : tag!.Trim();
        }

        /// <summary>The About section's line, such as "Installed version v1.0.2, built from commit 3b7148bc04de."</summary>
        public static string Line(Assembly assembly)
        {
            var release = ReleaseOf(assembly);
            return release == null
                ? $"Installed version {Of(assembly)}, built from source. Builds from source don't check for updates."
                : $"Installed version {release}, built from commit {Of(assembly)}.";
        }
    }
}
