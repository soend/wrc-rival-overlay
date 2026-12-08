using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

/// <summary>The places the app looks for SimHub, in the order <c>tools/install-from-source.ps1</c> looks.</summary>
public sealed class SimHubFoldersTests
{
    [Fact]
    public void The_environment_variable_comes_first_then_the_uninstall_entries_then_Program_Files()
    {
        var entries = new[] { new UninstallEntry("SimHub version 9.9", @"D:\Games\SimHub", null) };

        var candidates = SimHubFolders.Candidates(@"E:\SimHub", entries, @"C:\Program Files (x86)", @"C:\Program Files");

        Assert.Equal(new[] { @"E:\SimHub", @"D:\Games\SimHub", @"C:\Program Files (x86)\SimHub", @"C:\Program Files\SimHub" },
            candidates.Select(c => c.Replace('/', '\\')));
    }

    [Fact]
    public void Only_entries_whose_name_starts_with_SimHub_count_in_any_case()
    {
        var entries = new[]
        {
            new UninstallEntry("Some other program", @"D:\Other", null),
            new UninstallEntry("simhub", @"D:\Lower", null),
            new UninstallEntry(null, @"D:\NoName", null),
            new UninstallEntry("My SimHub", @"D:\Inside", null),
        };

        Assert.Equal(new[] { @"D:\Lower" }, SimHubFolders.Candidates(null, entries, null, null));
    }

    [Fact]
    public void The_install_location_loses_its_quotes()
    {
        var entries = new[] { new UninstallEntry("SimHub", "\"D:\\Games\\SimHub\"", null) };

        Assert.Equal(new[] { @"D:\Games\SimHub" }, SimHubFolders.Candidates(null, entries, null, null));
    }

    [Fact]
    public void The_display_icon_gives_its_folder_without_the_icon_number_or_quotes()
    {
        var entries = new[] { new UninstallEntry("SimHub", "", "\"D:\\Games\\SimHub\\SimHubWPF.exe\",0") };

        Assert.Equal(new[] { @"D:\Games\SimHub" }, SimHubFolders.Candidates(null, entries, null, null).Select(c => c.Replace('/', '\\')));
    }

    [Fact]
    public void Both_the_install_location_and_the_icon_folder_are_tried()
    {
        var entries = new[] { new UninstallEntry("SimHub", @"D:\Old", @"D:\New\SimHubWPF.exe") };

        Assert.Equal(new[] { @"D:\Old", @"D:\New" }, SimHubFolders.Candidates(null, entries, null, null).Select(c => c.Replace('/', '\\')));
    }

    [Fact]
    public void Empty_values_are_skipped()
    {
        var entries = new[] { new UninstallEntry("SimHub", "  ", "") };

        Assert.Empty(SimHubFolders.Candidates("", entries, "", null));
    }
}
