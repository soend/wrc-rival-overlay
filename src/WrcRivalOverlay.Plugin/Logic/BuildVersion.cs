using System.Linq;
using System.Reflection;

namespace WrcRivalOverlay.Plugin.Logic
{
    /// <summary>The installed version: the git commit the plugin was built from, stamped by the project file.</summary>
    public static class BuildVersion
    {
        public const string MetadataKey = "GitCommit";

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
    }
}
