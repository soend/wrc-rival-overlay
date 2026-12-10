using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public sealed class CrashLogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wrc-crash-log-" + Guid.NewGuid().ToString("N"));
    private readonly DateTime _now = new(2026, 12, 8, 18, 5, 9, 250, DateTimeKind.Local);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    private string LogsFolder => Path.Combine(_folder, "logs");

    private string CrashFile => Path.Combine(_folder, "crash.txt");

    private CrashLog Crashes() => new(new DailyLog(LogsFolder, () => _now), CrashFile, () => _now);

    private static Exception Thrown()
    {
        try
        {
            throw new InvalidOperationException("The window could not load.");
        }
        catch (InvalidOperationException e)
        {
            return e;
        }
    }

    [Fact]
    public void An_exception_goes_into_the_log_on_a_line_that_starts_with_the_searched_words()
    {
        Crashes().Write("at start-up", Thrown());

        var text = File.ReadAllText(Path.Combine(LogsFolder, "2026-12-08.log"));
        Assert.StartsWith("18:05:09.250 Unhandled exception at start-up: System.InvalidOperationException: The window could not load.", text);
        Assert.Contains(nameof(Thrown), text);
        Assert.False(File.Exists(CrashFile));
    }

    [Fact]
    public void When_the_log_cannot_be_written_the_exception_goes_into_crash_txt()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(LogsFolder, "a file where the logs folder should be");

        Crashes().Write("on the UI thread", Thrown());

        Assert.StartsWith("2026-12-08 18:05:09.250 Unhandled exception on the UI thread: System.InvalidOperationException",
            File.ReadAllText(CrashFile));
    }

    [Fact]
    public void Nothing_throws_when_neither_file_can_be_written()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(LogsFolder, "a file where the logs folder should be");
        var crashes = new CrashLog(new DailyLog(LogsFolder, () => _now), Path.Combine(LogsFolder, "crash.txt"), () => _now);

        crashes.Write("on a worker thread", Thrown());
    }
}
