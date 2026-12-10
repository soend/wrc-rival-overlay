using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.Core.Tests.Host;

/// <summary>The settings.json both hosts share, and the copy SimHub saved that fills it once.</summary>
public sealed class SharedSettingsFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wrc-shared-settings-" + Guid.NewGuid().ToString("N"));
    private readonly PluginPaths _paths;
    private readonly List<string> _log = new();
    private readonly SharedSettingsFile _file;

    public SharedSettingsFileTests()
    {
        _paths = new PluginPaths(_folder);
        _file = new SharedSettingsFile(_paths.SettingsFile, _log.Add);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    [Fact]
    public void The_paths_of_the_shared_and_the_app_files()
    {
        var data = Path.Combine(_folder, "WrcRivalOverlay");

        Assert.Equal(Path.Combine(data, "settings.json"), _paths.SettingsFile);
        Assert.Equal(Path.Combine(data, "app.json"), _paths.AppSettingsFile);
        Assert.Equal(Path.Combine(data, "app-preview"), _paths.AppPreviewProfileFolder);
        Assert.Equal(Path.Combine(data, "logs"), _paths.LogsFolder);
        Assert.Equal(Path.Combine(data, "telemetry-saves"), _paths.TelemetrySavesFolder);
    }

    [Fact]
    public void Saved_settings_load_back_from_one_flat_object()
    {
        _file.Save(new PluginSettings { TowerOn = false, Port = 9100, Corner = OverlayCorner.BottomLeft });

        var loaded = _file.Load();
        var json = JObject.Parse(File.ReadAllText(_paths.SettingsFile));

        Assert.False(loaded.TowerOn);
        Assert.Equal(9100, loaded.Port);
        Assert.Equal(OverlayCorner.BottomLeft, loaded.Corner);
        Assert.Equal(9100, (int)json["Port"]!);
        Assert.All(json.Properties(), p => Assert.NotEqual(JTokenType.Object, p.Value.Type));
        Assert.False(File.Exists(_paths.SettingsFile + ".new"));
    }

    [Fact]
    public void A_missing_file_loads_as_defaults()
    {
        var loaded = _file.Load();

        Assert.Equal(PluginSettings.DefaultPort, loaded.Port);
        Assert.False(File.Exists(_paths.SettingsFile));
    }

    [Fact]
    public void Saving_again_replaces_the_file()
    {
        _file.Save(new PluginSettings { Port = 9100 });
        _file.Save(new PluginSettings { Port = 9200 });

        Assert.Equal(9200, _file.Load().Port);
        Assert.False(File.Exists(_paths.SettingsFile + ".new"));
    }

    [Fact]
    public void Unknown_keys_survive_a_load_a_change_and_a_save()
    {
        Directory.CreateDirectory(_paths.DataFolder);
        File.WriteAllText(_paths.SettingsFile, """{"Port":9100,"WindowTheme":"dark","FutureList":[1,2]}""");

        var settings = _file.Load();
        settings.TowerOn = false;
        _file.Save(settings.Normalized());
        var json = JObject.Parse(File.ReadAllText(_paths.SettingsFile));

        Assert.Equal("dark", (string?)json["WindowTheme"]);
        Assert.Equal(new[] { 1, 2 }, json["FutureList"]!.Values<int>());
        Assert.False((bool)json["TowerOn"]!);
        Assert.Equal(9100, (int)json["Port"]!);
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("")]
    [InlineData("[1,2]")]
    [InlineData("""{"Port":"nine"}""")]
    public void A_damaged_file_gives_defaults_and_a_log_line_and_stays_as_it_was(string damaged)
    {
        Directory.CreateDirectory(_paths.DataFolder);
        File.WriteAllText(_paths.SettingsFile, damaged);
        var filled = 0;

        var loaded = _file.LoadOrCreate(() =>
        {
            filled++;
            return new PluginSettings { Port = 9300 };
        });

        Assert.Equal(PluginSettings.DefaultPort, loaded.Port);
        Assert.Equal(0, filled);
        Assert.Equal(damaged, File.ReadAllText(_paths.SettingsFile));
        Assert.Contains(_log, l => l.StartsWith("settings.json could not be read", StringComparison.Ordinal) && l.Contains("defaults", StringComparison.Ordinal));
    }

    [Fact]
    public void The_file_is_made_once_from_the_first_fill()
    {
        var filled = 0;
        PluginSettings? Fill()
        {
            filled++;
            return new PluginSettings { Port = 9300, TowerOn = false };
        }

        var first = _file.LoadOrCreate(Fill);
        _file.Save(new PluginSettings { Port = 9400 });
        var second = _file.LoadOrCreate(Fill);

        Assert.Equal(1, filled);
        Assert.Equal(9300, first.Port);
        Assert.False(first.TowerOn);
        Assert.Equal(9400, second.Port);
    }

    [Fact]
    public void Without_a_first_fill_the_file_is_made_from_defaults()
    {
        var loaded = _file.LoadOrCreate(() => null);

        Assert.Equal(PluginSettings.DefaultPort, loaded.Port);
        Assert.True(File.Exists(_paths.SettingsFile));
        Assert.Equal(PluginSettings.DefaultPort, _file.Load().Port);
    }

    [Fact]
    public void SimHubs_copy_is_read_from_its_plugin_data_folder()
    {
        var simHub = Path.Combine(_folder, "SimHub");
        Directory.CreateDirectory(Path.Combine(simHub, "PluginsData", "Common"));
        File.WriteAllText(Path.Combine(simHub, "PluginsData", "Common", "RivalTowerPlugin.Settings.json"),
            """{"TowerOn":false,"Port":9500,"PinnedClubId":"10002","LastRally":{"ClubId":"10002","RallyId":"20001"}}""");

        var read = SimHubSettingsFile.Read(simHub);

        Assert.NotNull(read);
        Assert.False(read!.TowerOn);
        Assert.Equal(9500, read.Port);
        Assert.Equal("10002", read.PinnedClubId);
        Assert.Empty(read.UnknownKeys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{not json")]
    [InlineData("null")]
    public void SimHubs_copy_is_null_when_missing_or_not_json(string? content)
    {
        var simHub = Path.Combine(_folder, "SimHub");
        if (content != null)
        {
            Directory.CreateDirectory(Path.Combine(simHub, "PluginsData", "Common"));
            File.WriteAllText(Path.Combine(simHub, "PluginsData", "Common", "RivalTowerPlugin.Settings.json"), content);
        }

        Assert.Null(SimHubSettingsFile.Read(simHub));
    }
}
