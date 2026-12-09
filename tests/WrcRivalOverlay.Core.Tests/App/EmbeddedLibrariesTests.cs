using System.Reflection;
using System.Text;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public sealed class EmbeddedLibrariesTests : IDisposable
{
    private const string Loader = "runtimes/win-x64/native/WebView2Loader.dll";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "wrc-embedded-libraries-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, byte[]> _files = new()
    {
        ["WrcRivalOverlay.Host.dll"] = Encoding.ASCII.GetBytes("the host"),
        ["WrcRivalOverlay.Host.pdb"] = Encoding.ASCII.GetBytes("the host's line numbers"),
        ["Wpf.Ui.dll"] = new byte[200_000],
        [Loader] = Encoding.ASCII.GetBytes("the native loader"),
    };
    private readonly List<string> _loaded = [];
    private int _opened;

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    private EmbeddedLibraries Libraries(string build = "build-a") => new(
        _files.Keys,
        name =>
        {
            _opened++;
            return new MemoryStream(_files[name]);
        },
        _root,
        build,
        path =>
        {
            _loaded.Add(path);
            return typeof(EmbeddedLibrariesTests).Assembly;
        });

    private string FileOf(string name, string build = "build-a") =>
        Path.Combine(_root, build, name.Replace('/', Path.DirectorySeparatorChar));

    [Fact]
    public void Unpacking_writes_every_file_into_the_builds_folder_in_the_builds_layout()
    {
        var libraries = Libraries();

        libraries.Unpack();

        Assert.Equal(Path.Combine(_root, "build-a"), libraries.Folder);
        Assert.True(libraries.Unpacked);
        foreach (var file in _files)
            Assert.Equal(file.Value, File.ReadAllBytes(FileOf(file.Key)));
        Assert.Equal(_files.Count, Directory.GetFiles(libraries.Folder, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void A_file_that_already_matches_is_not_written_again()
    {
        Libraries().Unpack();
        var long_ago = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var name in _files.Keys)
            File.SetLastWriteTimeUtc(FileOf(name), long_ago);

        Libraries().Unpack();

        foreach (var name in _files.Keys)
            Assert.Equal(long_ago, File.GetLastWriteTimeUtc(FileOf(name)));
    }

    [Theory]
    [InlineData("the hose")]
    [InlineData("the host, damaged")]
    [InlineData("")]
    public void A_file_that_differs_from_the_exes_copy_is_replaced(string damaged)
    {
        Libraries().Unpack();
        File.WriteAllText(FileOf("WrcRivalOverlay.Host.dll"), damaged);

        Libraries().Unpack();

        Assert.Equal(_files["WrcRivalOverlay.Host.dll"], File.ReadAllBytes(FileOf("WrcRivalOverlay.Host.dll")));
    }

    [Fact]
    public void A_missing_file_is_written_back()
    {
        Libraries().Unpack();
        File.Delete(FileOf(Loader));

        Libraries().Unpack();

        Assert.Equal(_files[Loader], File.ReadAllBytes(FileOf(Loader)));
    }

    [Fact]
    public void Unpacking_leaves_no_draft_files_behind()
    {
        Libraries().Unpack();

        Assert.Empty(Directory.GetFiles(_root, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void One_copy_of_the_app_reads_the_exe_once_however_often_it_is_asked()
    {
        var libraries = Libraries();

        libraries.Unpack();
        libraries.Unpack();

        Assert.Equal(_files.Count, _opened);
    }

    [Fact]
    public void A_dll_the_exe_carries_is_unpacked_and_loaded_from_the_builds_folder()
    {
        var libraries = Libraries();

        var found = libraries.Resolve("WrcRivalOverlay.Host, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null");

        Assert.Same(typeof(EmbeddedLibrariesTests).Assembly, found);
        Assert.Equal([FileOf("WrcRivalOverlay.Host.dll")], _loaded);
        Assert.True(File.Exists(FileOf(Loader)));
        Assert.Null(libraries.Failure);
    }

    [Fact]
    public void The_same_dll_is_loaded_once_whatever_version_or_letter_case_is_asked_for()
    {
        var libraries = Libraries();

        var first = libraries.Resolve("Wpf.Ui, Version=4.3.0.0, Culture=neutral, PublicKeyToken=11f9f5cc97b3ffd6");
        var second = libraries.Resolve("wpf.ui");
        var third = libraries.Resolve("Wpf.Ui, Version=9.9.9.9");

        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.Same(first, third);
        Assert.Single(_loaded);
    }

    [Theory]
    [InlineData("Wpf.Ui.resources, Version=4.3.0.0, Culture=et, PublicKeyToken=11f9f5cc97b3ffd6")]
    [InlineData("System.Windows.Forms")]
    [InlineData("WebView2Loader")]
    [InlineData("runtimes/win-x64/native/WebView2Loader")]
    [InlineData("")]
    public void A_dll_the_exe_does_not_carry_gets_no_answer_and_unpacks_nothing(string asked)
    {
        var libraries = Libraries();

        Assert.Null(libraries.Resolve(asked));

        Assert.False(libraries.Unpacked);
        Assert.False(Directory.Exists(_root));
        Assert.Empty(_loaded);
        Assert.Null(libraries.Failure);
    }

    [Fact]
    public void A_folder_that_cannot_be_written_is_kept_as_the_failure_and_the_dll_gets_no_answer()
    {
        // A file where the build's folder should go.
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "build-a"), "in the way");
        var libraries = Libraries();

        Assert.Null(libraries.Resolve("WrcRivalOverlay.Host"));
        Assert.Null(libraries.Resolve("WrcRivalOverlay.Host"));

        Assert.NotNull(libraries.Failure);
        Assert.False(libraries.Unpacked);
        Assert.Empty(_loaded);
    }

    [Fact]
    public void Removing_other_builds_deletes_their_folders_and_keeps_this_one()
    {
        Libraries("build-old").Unpack();
        Libraries("build-older").Unpack();
        var libraries = Libraries();
        libraries.Unpack();

        libraries.RemoveOtherBuilds();

        Assert.Equal([libraries.Folder], Directory.GetDirectories(_root));
        Assert.True(File.Exists(FileOf("Wpf.Ui.dll")));
    }

    [Fact]
    public void A_copy_that_found_its_dlls_beside_the_exe_removes_no_folders()
    {
        Libraries("build-old").Unpack();

        Libraries().RemoveOtherBuilds();

        Assert.True(File.Exists(FileOf("Wpf.Ui.dll", "build-old")));
    }

    [Fact]
    public void Removing_other_builds_before_any_folder_exists_does_nothing()
    {
        Libraries().RemoveOtherBuilds();

        Assert.False(Directory.Exists(_root));
    }

    [Theory]
    [InlineData("../WrcRivalOverlay.Host.dll")]
    [InlineData("runtimes/../../signin.dat")]
    [InlineData("/WrcRivalOverlay.Host.dll")]
    [InlineData("runtimes//WebView2Loader.dll")]
    [InlineData("C:/Windows/WebView2Loader.dll")]
    [InlineData("runtimes\\WebView2Loader.dll")]
    [InlineData("")]
    public void A_file_name_that_could_leave_the_builds_folder_is_refused(string name)
    {
        Assert.Throws<ArgumentException>(() => new EmbeddedLibraries([name], _ => new MemoryStream(), _root, "build-a"));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("")]
    public void A_build_name_that_is_not_one_plain_name_is_refused(string build)
    {
        Assert.Throws<ArgumentException>(() => new EmbeddedLibraries(_files.Keys, name => new MemoryStream(_files[name]), _root, build));
    }

    [Fact]
    public void An_exes_files_are_its_resources_whose_names_start_with_lib()
    {
        // The test assembly carries none, so it reads as an exe with nothing to unpack.
        var libraries = EmbeddedLibraries.From(typeof(EmbeddedLibrariesTests).Assembly, _root);

        Assert.Equal(
            Path.Combine(_root, typeof(EmbeddedLibrariesTests).Assembly.ManifestModule.ModuleVersionId.ToString("N")),
            libraries.Folder);
        Assert.Null(libraries.Resolve(typeof(Assembly).Assembly.FullName!));
        libraries.Unpack();
        Assert.False(Directory.Exists(libraries.Folder));
    }
}
