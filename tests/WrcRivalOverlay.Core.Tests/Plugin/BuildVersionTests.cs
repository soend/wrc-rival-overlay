using System.Reflection;
using System.Reflection.Emit;
using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

public class BuildVersionTests
{
    [Fact]
    public void The_version_is_the_stamped_commit()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Stamped"), AssemblyBuilderAccess.Run);
        assembly.SetCustomAttribute(new CustomAttributeBuilder(
            typeof(AssemblyMetadataAttribute).GetConstructor(new[] { typeof(string), typeof(string) })!,
            new object[] { "GitCommit", "bb52a340e6f8+changes" }));

        Assert.Equal("bb52a340e6f8+changes", BuildVersion.Of(assembly));
    }

    [Fact]
    public void Without_a_stamp_the_version_is_unknown()
    {
        Assert.Equal("unknown", BuildVersion.Of(typeof(BuildVersionTests).Assembly));
    }

    [Fact]
    public void A_release_build_has_its_tag()
    {
        var assembly = Stamped(("GitCommit", "bb52a340e6f8"), ("ReleaseVersion", "v1.0.2"));

        Assert.Equal("v1.0.2", BuildVersion.ReleaseOf(assembly));
        Assert.Equal("Installed version v1.0.2, built from commit bb52a340e6f8.", BuildVersion.Line(assembly));
    }

    [Fact]
    public void A_build_from_source_has_no_release_and_says_so()
    {
        var assembly = Stamped(("GitCommit", "bb52a340e6f8+changes"));

        Assert.Null(BuildVersion.ReleaseOf(assembly));
        Assert.Equal("Installed version bb52a340e6f8+changes, built from source. Builds from source don't check for updates.",
            BuildVersion.Line(assembly));
    }

    private static Assembly Stamped(params (string Key, string Value)[] metadata)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Stamped"), AssemblyBuilderAccess.Run);
        foreach (var (key, value) in metadata)
            assembly.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(AssemblyMetadataAttribute).GetConstructor(new[] { typeof(string), typeof(string) })!,
                new object[] { key, value }));
        return assembly;
    }

    [Fact]
    public void The_plugin_build_stamps_the_commit()
    {
        // The plugin project is not referenced from here, so read its last build from disk if there is one.
        var built = Directory.Exists(Path.Combine(Fixtures.RepoRoot, "src", "WrcRivalOverlay.Plugin", "bin"))
            ? Directory.GetFiles(Path.Combine(Fixtures.RepoRoot, "src", "WrcRivalOverlay.Plugin", "bin"), "WrcRivalOverlay.Plugin.dll", SearchOption.AllDirectories)
            : Array.Empty<string>();
        foreach (var path in built)
        {
            using var stream = File.OpenRead(path);
            using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
            var md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
            var values = md.GetAssemblyDefinition().GetCustomAttributes()
                .Select(h => md.GetCustomAttribute(h))
                .Select(a => System.Text.Encoding.UTF8.GetString(md.GetBlobBytes(a.Value)))
                .Where(text => text.Contains(BuildVersion.MetadataKey))
                .ToList();
            Assert.Single(values);
            Assert.Matches("GitCommit.+([0-9a-f]{12}(\\+changes)?|unknown)", values[0]);
        }
    }
}
