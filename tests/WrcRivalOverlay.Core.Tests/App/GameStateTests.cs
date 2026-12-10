using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public sealed class GameStateTests : IDisposable
{
    private static readonly DateTime GameStart = new DateTime(2026, 12, 8, 18, 0, 0, DateTimeKind.Utc);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wrc-game-state-" + Guid.NewGuid().ToString("N"));
    private readonly FakeProcesses _processes = new FakeProcesses();

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private GameState State(DateTime? lastChange = null) =>
        new GameState(new FixedFolders(_folder), _processes, lastChange);

    private void WriteLog(DateTime time)
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "log.txt");
        File.WriteAllText(path, "Loaded Telemetry Config.");
        File.SetLastWriteTimeUtc(path, time);
    }

    [Fact]
    public void The_game_is_looked_for_by_the_name_WRC()
    {
        _processes.Running.Add("WRC");

        var status = State().Check();

        Assert.True(status.IsGameRunning);
        Assert.Equal(new[] { "WRC" }, _processes.Asked);
    }

    [Fact]
    public void The_log_files_time_is_the_games_start()
    {
        WriteLog(GameStart);

        Assert.Equal(GameStart, State().Check().LogTimeUtc);
    }

    [Fact]
    public void Without_log_txt_there_is_no_start_time()
    {
        Assert.Null(State().Check().LogTimeUtc);
    }

    [Fact]
    public void A_change_after_the_running_game_started_needs_a_restart()
    {
        _processes.Running.Add("WRC");
        WriteLog(GameStart);

        Assert.True(State(GameStart.AddMinutes(5)).Check().RestartNeeded);
    }

    [Fact]
    public void A_change_before_the_game_started_needs_none()
    {
        _processes.Running.Add("WRC");
        WriteLog(GameStart);

        Assert.False(State(GameStart.AddMinutes(-5)).Check().RestartNeeded);
    }

    [Fact]
    public void A_change_while_the_game_is_closed_needs_none()
    {
        WriteLog(GameStart);

        Assert.False(State(GameStart.AddMinutes(5)).Check().RestartNeeded);
    }

    [Fact]
    public void A_running_game_with_no_log_yet_needs_a_restart_after_a_change()
    {
        _processes.Running.Add("WRC");

        Assert.True(State(GameStart).Check().RestartNeeded);
    }

    [Fact]
    public void No_change_by_the_app_needs_no_restart()
    {
        _processes.Running.Add("WRC");

        Assert.False(State().Check().RestartNeeded);
    }

    [Fact]
    public void A_valid_packet_clears_the_restart_until_the_next_change()
    {
        _processes.Running.Add("WRC");
        WriteLog(GameStart);
        var state = State(GameStart.AddMinutes(5));

        state.NotePacket();
        Assert.False(state.Check().RestartNeeded);

        state.NoteChange(GameStart.AddMinutes(10));
        Assert.True(state.Check().RestartNeeded);
        Assert.Equal(GameStart.AddMinutes(10), state.LastChangeUtc);
    }

    private sealed class FakeProcesses : IProcessCheck
    {
        public HashSet<string> Running { get; } = new HashSet<string>();
        public List<string> Asked { get; } = new List<string>();

        public bool IsRunning(string processName)
        {
            Asked.Add(processName);
            return Running.Contains(processName);
        }
    }

    private sealed class FixedFolders : IGameFolders
    {
        public FixedFolders(string telemetryFolder) => TelemetryFolder = telemetryFolder;

        public string TelemetryFolder { get; }
    }
}
