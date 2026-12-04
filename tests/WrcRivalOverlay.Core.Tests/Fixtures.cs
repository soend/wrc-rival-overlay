namespace WrcRivalOverlay.Core.Tests;

/// <summary>Reads the Rally Scandia fixtures straight from the repo.</summary>
internal static class Fixtures
{
    public const string DriverId = "driverId";

    public static readonly string RepoRoot = FindRepoRoot();

    public static readonly string RaceNetFolder = Path.Combine(RepoRoot, "fixtures", "rally-scandia-2026-10", "racenet");

    /// <summary>The Driver's October 2026 Time Trial run of Bergsøytjønn, with the friends board saved in November.</summary>
    public static readonly string TimeTrialFolder = Path.Combine(RepoRoot, "fixtures", "time-trial-bergsoytjonn-2026-10", "racenet");

    public static readonly string TimeTrialRecording =
        Path.Combine(RepoRoot, "fixtures", "time-trial-bergsoytjonn-2026-10", "recording", "samples.csv.gz");

    /// <summary>The Driver's December 2026 Rally Japan, with the RaceNet answers the plugin saved while it was driven.</summary>
    public static readonly string JapanFolder = Path.Combine(RepoRoot, "fixtures", "rally-japan-2026-12");

    public static string Read(string fileName) => File.ReadAllText(Path.Combine(RaceNetFolder, fileName));

    public static bool Exists(string fileName) => File.Exists(Path.Combine(RaceNetFolder, fileName));

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "fixtures")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("No fixtures folder above " + AppContext.BaseDirectory);
    }
}
