using System.Globalization;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public sealed class DailyLogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wrc-daily-log-" + Guid.NewGuid().ToString("N"));
    private DateTime _now = new(2026, 12, 8, 18, 5, 9, 250, DateTimeKind.Local);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    private DailyLog Log() => new(_folder, () => _now);

    private string[] Files() => Directory.GetFiles(_folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray()!;

    [Fact]
    public void Each_line_goes_into_the_days_file_with_its_time()
    {
        var log = Log();

        log.Write("Starting, version v1.3.0.");
        _now = _now.AddSeconds(2);
        log.Write("Sign-in: resumed.");

        Assert.Equal(new[] { "2026-12-08.log" }, Files());
        Assert.Equal(new[] { "18:05:09.250 Starting, version v1.3.0.", "18:05:11.250 Sign-in: resumed." },
            File.ReadAllLines(Path.Combine(_folder, "2026-12-08.log")));
    }

    [Fact]
    public void A_new_day_starts_a_new_file()
    {
        var log = Log();

        log.Write("one");
        _now = new DateTime(2026, 12, 9, 0, 0, 1, DateTimeKind.Local);
        log.Write("two");

        Assert.Equal(new[] { "2026-12-08.log", "2026-12-09.log" }, Files());
    }

    [Fact]
    public void The_last_seven_days_are_kept_and_older_days_deleted()
    {
        Directory.CreateDirectory(_folder);
        for (var daysAgo = 1; daysAgo <= 10; daysAgo++)
            File.WriteAllText(Path.Combine(_folder, _now.AddDays(-daysAgo).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log"), "old");
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "not a log");

        Log().Write("today");

        Assert.Equal(new[]
        {
            "2026-12-02.log", "2026-12-03.log", "2026-12-04.log", "2026-12-05.log", "2026-12-06.log", "2026-12-07.log",
            "2026-12-08.log", "notes.txt",
        }, Files());
    }

    [Fact]
    public void Lines_written_from_many_threads_all_arrive_whole()
    {
        var log = Log();

        Parallel.For(0, 400, i => log.Write("line " + i));

        var lines = File.ReadAllLines(Path.Combine(_folder, "2026-12-08.log"));
        Assert.Equal(400, lines.Length);
        Assert.Equal(Enumerable.Range(0, 400).Select(i => "line " + i).OrderBy(l => l, StringComparer.Ordinal),
            lines.Select(l => l.Substring(13)).OrderBy(l => l, StringComparer.Ordinal));
    }

    [Fact]
    public void A_log_that_cannot_be_written_does_not_throw()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_folder)!);
        File.WriteAllText(_folder, "a file where the folder should be");
        try
        {
            Log().Write("lost");
        }
        finally
        {
            File.Delete(_folder);
        }
    }

    [Fact]
    public void Trying_a_line_says_whether_it_was_written()
    {
        Assert.True(Log().TryWrite("kept"));

        Assert.Equal(new[] { "18:05:09.250 kept" }, File.ReadAllLines(Path.Combine(_folder, "2026-12-08.log")));
    }

    [Fact]
    public void Trying_a_line_the_log_cannot_take_says_so()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_folder)!);
        File.WriteAllText(_folder, "a file where the folder should be");
        try
        {
            Assert.False(Log().TryWrite("lost"));
        }
        finally
        {
            File.Delete(_folder);
        }
    }
}
