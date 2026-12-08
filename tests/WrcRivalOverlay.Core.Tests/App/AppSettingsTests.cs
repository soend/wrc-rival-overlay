using Newtonsoft.Json.Linq;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public sealed class AppSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wrc-app-settings-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = new();

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    private string FilePath => Path.Combine(_folder, "app.json");

    private AppSettingsFile File_() => new(FilePath, _log.Add);

    [Fact]
    public void Without_a_file_the_settings_are_the_defaults()
    {
        var settings = File_().Load();

        Assert.Null(settings.WindowWidth);
        Assert.Null(settings.LastConfigChangeUtc);
        Assert.False(settings.TrayNoticeShown);
        Assert.False(settings.SaveTelemetry);
        Assert.Empty(_log);
    }

    [Fact]
    public void What_is_saved_reads_back()
    {
        var change = new DateTime(2026, 12, 8, 18, 30, 5, DateTimeKind.Utc);
        File_().Save(new AppSettings
        {
            WindowLeft = 100,
            WindowTop = 50.5,
            WindowWidth = 1200,
            WindowHeight = 800,
            WindowMaximized = true,
            LastConfigChangeUtc = change,
            TrayNoticeShown = true,
            SaveTelemetry = true,
        });

        var settings = File_().Load();

        Assert.Equal((100, 50.5, 1200, 800), (settings.WindowLeft, settings.WindowTop, settings.WindowWidth, settings.WindowHeight));
        Assert.True(settings.WindowMaximized);
        Assert.Equal(change, settings.LastConfigChangeUtc);
        Assert.Equal(DateTimeKind.Utc, settings.LastConfigChangeUtc!.Value.Kind);
        Assert.True(settings.TrayNoticeShown);
        Assert.True(settings.SaveTelemetry);
    }

    [Fact]
    public void Keys_a_newer_app_wrote_are_kept_when_saving()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "{\"SaveTelemetry\":true,\"SomethingNew\":{\"a\":[1,2]}}");
        var file = File_();

        var settings = file.Load();
        var copy = settings.Clone();
        copy.TrayNoticeShown = true;
        file.Save(copy);

        var json = JObject.Parse(File.ReadAllText(FilePath));
        Assert.True(JToken.DeepEquals(JToken.Parse("{\"a\":[1,2]}"), json["SomethingNew"]));
        Assert.True((bool)json["TrayNoticeShown"]!);
        Assert.True((bool)json["SaveTelemetry"]!);
    }

    [Fact]
    public void A_clone_shares_nothing()
    {
        var settings = new AppSettings();
        settings.UnknownKeys["x"] = new JArray(1);

        var copy = settings.Clone();
        ((JArray)copy.UnknownKeys["x"]!).Add(2);
        copy.SaveTelemetry = true;

        Assert.Single((JArray)settings.UnknownKeys["x"]!);
        Assert.False(settings.SaveTelemetry);
    }

    [Fact]
    public void A_damaged_file_gives_the_defaults_and_a_log_line()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "{ not json");

        var settings = File_().Load();

        Assert.False(settings.SaveTelemetry);
        Assert.StartsWith("app.json could not be read", Assert.Single(_log), StringComparison.Ordinal);
    }

    [Fact]
    public void Saving_goes_through_a_temporary_file_and_leaves_none_behind()
    {
        var file = File_();
        file.Save(new AppSettings { SaveTelemetry = true });
        file.Save(new AppSettings { SaveTelemetry = false });

        Assert.Equal(new[] { "app.json" }, Directory.GetFiles(_folder).Select(Path.GetFileName));
        Assert.False(file.Load().SaveTelemetry);
    }
}
