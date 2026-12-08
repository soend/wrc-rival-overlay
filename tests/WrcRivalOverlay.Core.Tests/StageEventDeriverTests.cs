using WrcRivalOverlay.Core.RaceNet;
using WrcRivalOverlay.Core.Telemetry;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>Events from the Rally Scandia recording, then from short made-up sequences for what the recording lacks.</summary>
public class StageEventDeriverTests
{
    private static List<StageEvent> PushAll(StageEventDeriver deriver, IEnumerable<TelemetrySample> samples) =>
        samples.SelectMany(deriver.Push).ToList();

    private static IReadOnlyList<long> DriverSplits(int stage) =>
        SplitsResponse.ParseSplitDurations(Fixtures.Read($"ss{stage}-splits-{Fixtures.DriverId}.json"))!;

    [Fact]
    public void The_recording_starts_the_shakedown_then_six_stages()
    {
        var events = PushAll(new StageEventDeriver(), Recording.Scandia.Select(r => r.Sample));

        var starts = events.OfType<StageStarted>().ToList();
        Assert.Equal(new[] { 89, 89, 95, 88, 96, 87, 98 }, starts.Select(s => s.RouteId));
        Assert.Equal(new[] { false, true, true, true, true, true, true }, starts.Select(s => s.IsClubStage));
        Assert.True(starts[0].Shakedown);
        Assert.All(starts, s => Assert.Equal(21, s.VehicleClassId));
    }

    [Fact]
    public void Every_run_finishes_with_its_result_time()
    {
        var events = PushAll(new StageEventDeriver(), Recording.Scandia.Select(r => r.Sample));

        // The shakedown is one eighth of SS1's route. The stage times are the Driver's board times.
        Assert.Equal(new long[] { 86_262, 496_278, 331_073, 538_757, 330_245, 546_647, 245_116 },
            events.OfType<StageFinished>().Select(f => f.StageTimeMs));
        Assert.Empty(events.OfType<StageRetired>());
    }

    [Fact]
    public void Without_a_split_count_no_split_is_reported()
    {
        var events = PushAll(new StageEventDeriver(), Recording.Scandia.Select(r => r.Sample));

        Assert.Empty(events.OfType<SplitCrossed>());
    }

    [Theory]
    [InlineData(1, 8)]
    [InlineData(2, 4)]
    [InlineData(3, 8)]
    [InlineData(4, 4)]
    [InlineData(5, 8)]
    [InlineData(6, 4)]
    public void Split_durations_equal_the_Drivers_RaceNet_splits(int stage, int splitsTotal)
    {
        var deriver = new StageEventDeriver();
        var splits = new List<SplitCrossed>();
        var started = 0;
        foreach (var sample in Recording.Scandia.Select(r => r.Sample))
        {
            foreach (var e in deriver.Push(sample))
            {
                if (e is StageStarted && ++started == stage + 1)
                    splits.AddRange(deriver.SetSplitsTotal(splitsTotal).OfType<SplitCrossed>());
                if (e is SplitCrossed split && started == stage + 1)
                    splits.Add(split);
            }
        }

        // The finish is the last split, so the splits reported are all but the last.
        Assert.Equal(DriverSplits(stage).Take(splitsTotal - 1), splits.Select(s => s.DurationMs));
        Assert.Equal(Enumerable.Range(1, splitsTotal - 1), splits.Select(s => s.Split));
    }

    [Fact]
    public void The_finish_carries_every_split_time_the_game_sent_and_they_add_up_to_the_result()
    {
        var events = PushAll(new StageEventDeriver(), Recording.Scandia.Select(r => r.Sample));

        var finishes = events.OfType<StageFinished>().ToList();
        Assert.Empty(finishes[0].GameSplitsMs);
        for (var stage = 1; stage <= 6; stage++)
        {
            Assert.Equal(DriverSplits(stage), finishes[stage].GameSplitsMs);
            Assert.Equal(finishes[stage].StageTimeMs, finishes[stage].GameSplitsMs.Sum());
        }
    }

    [Fact]
    public void The_Time_Trial_run_s_split_times_add_up_to_its_result()
    {
        var events = PushAll(new StageEventDeriver(), RecordingReader.ReadFile(Fixtures.TimeTrialRecording).Select(r => r.Sample));

        var finish = Assert.Single(events.OfType<StageFinished>());
        Assert.Equal(4, finish.GameSplitsMs.Count);
        Assert.Equal(finish.StageTimeMs, finish.GameSplitsMs.Sum());
    }

    [Fact]
    public void The_game_s_split_times_do_not_need_a_split_count()
    {
        var run = new SyntheticRun(previousSplit: 53.354);
        var deriver = new StageEventDeriver();
        deriver.Push(run.Next(progress: 0));

        PushAll(deriver, run.Drive(toProgress: 0.3, splitAt: 0.25, splitSeconds: 60));
        PushAll(deriver, run.Drive(toProgress: 0.99));
        var finish = deriver.Push(run.Finish(resultSeconds: 240, lastSplitSeconds: 62)).OfType<StageFinished>().Single();

        Assert.Equal(new long[] { 60_000, 62_000 }, finish.GameSplitsMs);
    }

    // Made-up runs on a 4-split stage, for what the recording does not have.

    [Fact]
    public void A_stale_split_time_from_an_earlier_run_is_not_taken_as_the_first_split()
    {
        var run = new SyntheticRun(previousSplit: 53.354);
        var deriver = new StageEventDeriver();
        var events = PushAll(deriver, run.Drive(toProgress: 0.2));
        deriver.SetSplitsTotal(4);

        events.AddRange(PushAll(deriver, run.Drive(toProgress: 0.26, splitAt: 0.25, splitSeconds: 61.25)));

        Assert.Equal(61_250, Assert.Single(events.OfType<SplitCrossed>()).DurationMs);
    }

    [Fact]
    public void Without_a_split_time_from_the_game_no_split_is_reported_wherever_progress_is()
    {
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        deriver.Push(run.Next(progress: 0));
        deriver.SetSplitsTotal(4);

        Assert.Empty(PushAll(deriver, run.Drive(toProgress: 0.99)));
    }

    [Fact]
    public void Each_new_split_time_is_the_next_split_however_far_along_progress_is()
    {
        // Where the game's split points sit along stage_progress varies by stage, so progress plays no part.
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        deriver.Push(run.Next(progress: 0));
        deriver.SetSplitsTotal(4);

        var events = PushAll(deriver, run.Drive(toProgress: 0.1, splitAt: 0.05, splitSeconds: 20.125));
        events.AddRange(PushAll(deriver, run.Drive(toProgress: 0.7, splitAt: 0.65, splitSeconds: 95.5)));
        events.AddRange(PushAll(deriver, run.Drive(toProgress: 0.72, splitAt: 0.71, splitSeconds: 4.25)));

        var splits = events.Cast<SplitCrossed>().ToList();
        Assert.Equal(new[] { 1, 2, 3 }, splits.Select(s => s.Split));
        Assert.Equal(new long[] { 20_125, 95_500, 4_250 }, splits.Select(s => s.DurationMs));
    }

    [Fact]
    public void The_last_split_time_sent_with_the_finish_is_not_a_split_when_the_game_sent_none_for_a_split_before()
    {
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        deriver.Push(run.Next(progress: 0));
        deriver.SetSplitsTotal(4);

        var events = PushAll(deriver, run.Drive(toProgress: 0.3, splitAt: 0.25, splitSeconds: 60));
        events.AddRange(PushAll(deriver, run.Drive(toProgress: 0.99)));
        events.AddRange(deriver.Push(run.Finish(resultSeconds: 240, lastSplitSeconds: 62)));

        Assert.Equal(1, Assert.Single(events.OfType<SplitCrossed>()).Split);
        Assert.IsType<StageFinished>(events.Last());
    }

    [Fact]
    public void A_new_split_time_after_split_N_minus_1_is_not_a_split()
    {
        // Split N is the finish, which comes from stage_result_time.
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        deriver.Push(run.Next(progress: 0));
        deriver.SetSplitsTotal(2);

        var events = PushAll(deriver, run.Drive(toProgress: 0.6, splitAt: 0.5, splitSeconds: 60));
        events.AddRange(PushAll(deriver, run.Drive(toProgress: 0.99, splitAt: 0.98, splitSeconds: 59)));

        Assert.Equal(1, Assert.Single(events.Cast<SplitCrossed>()).Split);
    }

    [Fact]
    public void A_split_time_set_well_after_progress_passes_the_split_is_used()
    {
        // Seen on stream on a Japan stage: the game's split came about 1.4 s after progress reached k/N, so the stage
        // clock at k/N was used and the tower fell further behind the game's own split times at every split.
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        deriver.Push(run.Next(progress: 0));
        deriver.SetSplitsTotal(4);
        PushAll(deriver, run.Drive(toProgress: 0.25));

        var waiting = PushAll(deriver, Enumerable.Range(1, 90).Select(i => run.Next(progress: 0.25 + i * 0.0002)));
        var split = Assert.IsType<SplitCrossed>(Assert.Single(deriver.Push(run.Next(progress: 0.2682, previousSplit: 51.343))));

        Assert.Empty(waiting);
        Assert.Equal(51_343, split.DurationMs);
    }

    [Fact]
    public void A_split_time_set_before_progress_reaches_the_split_is_used()
    {
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        deriver.Push(run.Next(progress: 0));
        deriver.SetSplitsTotal(4);

        var events = PushAll(deriver, run.Drive(toProgress: 0.24, splitAt: 0.23, splitSeconds: 48.5));
        events.AddRange(PushAll(deriver, run.Drive(toProgress: 0.4)));

        var split = Assert.IsType<SplitCrossed>(Assert.Single(events.OfType<SplitCrossed>()));
        Assert.Equal(1, split.Split);
        Assert.Equal(48_500, split.DurationMs);
    }

    [Fact]
    public void A_split_time_set_five_packets_after_the_crossing_is_used()
    {
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        deriver.Push(run.Next(progress: 0));
        deriver.SetSplitsTotal(4);
        PushAll(deriver, run.Drive(toProgress: 0.24));

        var crossing = run.Next(progress: 0.25);
        deriver.Push(crossing);
        var repeats = PushAll(deriver, Enumerable.Repeat(crossing, 5));
        var waiting = PushAll(deriver, Enumerable.Range(1, 4).Select(i => run.Next(progress: 0.25 + i * 0.0001)));
        var split = Assert.IsType<SplitCrossed>(Assert.Single(deriver.Push(run.Next(progress: 0.2505, previousSplit: 59.9))));

        Assert.Empty(repeats);
        Assert.Empty(waiting);
        Assert.Equal(59_900, split.DurationMs);
    }

    [Fact]
    public void Setting_the_split_count_mid_run_reports_the_splits_already_passed()
    {
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        PushAll(deriver, run.Drive(toProgress: 0.3, splitAt: 0.25, splitSeconds: 60.5));
        PushAll(deriver, run.Drive(toProgress: 0.55, splitAt: 0.5, splitSeconds: 58.25));

        var passed = deriver.SetSplitsTotal(4).Cast<SplitCrossed>().ToList();
        var later = PushAll(deriver, run.Drive(toProgress: 0.8, splitAt: 0.75, splitSeconds: 62)).Cast<SplitCrossed>().ToList();

        Assert.Equal(new long[] { 60_500, 58_250 }, passed.Select(s => s.DurationMs));
        Assert.Equal(3, Assert.Single(later).Split);
        Assert.Equal(62_000, later[0].DurationMs);
        Assert.Empty(deriver.SetSplitsTotal(4));
    }

    [Fact]
    public void A_restart_is_a_stage_start_and_drops_the_split_count()
    {
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        deriver.Push(run.Next(progress: 0));
        deriver.SetSplitsTotal(4);
        PushAll(deriver, run.Drive(toProgress: 0.3, splitAt: 0.25, splitSeconds: 60.5));

        // The same session, with the stage clock back at zero.
        var restart = PushAll(deriver, new[] { run.Restart(newSession: false) });

        Assert.IsType<StageStarted>(Assert.Single(restart));
        Assert.Null(deriver.SplitsTotal);
        Assert.Empty(PushAll(deriver, run.Drive(toProgress: 0.3, splitAt: 0.25, splitSeconds: 59)));
        Assert.Equal(59_000, ((SplitCrossed)deriver.SetSplitsTotal(4).Single()).DurationMs);
    }

    [Fact]
    public void A_run_first_seen_with_the_clock_at_zero_is_not_joined_part_way()
    {
        var started = (StageStarted)new StageEventDeriver().Push(new SyntheticRun(previousSplit: 0).Next(progress: 0)).Single();

        Assert.False(started.JoinedPartWay);
    }

    [Fact]
    public void A_run_first_seen_with_the_clock_running_is_joined_part_way_until_the_next_run()
    {
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        run.Next(progress: 0);

        var joined = (StageStarted)deriver.Push(run.Next(progress: 0.3)).Single();
        PushAll(deriver, run.Drive(toProgress: 0.6, splitAt: 0.5, splitSeconds: 58.25));
        var restart = (StageStarted)deriver.Push(run.Restart(newSession: false)).Single();

        Assert.True(joined.JoinedPartWay);
        Assert.False(restart.JoinedPartWay);
    }

    [Fact]
    public void A_new_session_start_after_a_run_joined_part_way_is_not_joined_part_way()
    {
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        run.Next(progress: 0);
        deriver.Push(run.Next(progress: 0.1));

        var sample = run.Next(progress: 0.1001);
        sample.SessionStartUid = 99;

        Assert.False(((StageStarted)deriver.Push(sample).Single()).JoinedPartWay);
    }

    [Fact]
    public void A_new_session_start_is_a_stage_start_even_when_the_clock_does_not_fall()
    {
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        PushAll(deriver, run.Drive(toProgress: 0.1));

        var sample = run.Next(progress: 0.1001);
        sample.SessionStartUid = 99;

        Assert.IsType<StageStarted>(Assert.Single(deriver.Push(sample)));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Terminal_damage_retiring_or_disqualification_ends_the_run(int status)
    {
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        deriver.Push(run.Next(progress: 0));
        deriver.SetSplitsTotal(4);
        PushAll(deriver, run.Drive(toProgress: 0.2));

        var retired = deriver.Push(run.Next(progress: 0.2001, status: status));
        var after = PushAll(deriver, run.Drive(toProgress: 0.3, splitAt: 0.25, splitSeconds: 60, status: status));

        Assert.Equal(status, Assert.IsType<StageRetired>(Assert.Single(retired)).ResultStatus);
        Assert.Empty(after);
    }

    [Fact]
    public void A_pause_changes_nothing()
    {
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();
        deriver.Push(run.Next(progress: 0));
        deriver.SetSplitsTotal(4);
        PushAll(deriver, run.Drive(toProgress: 0.2));

        // Paused: new packets keep coming with the clock and progress standing still.
        var paused = PushAll(deriver, Enumerable.Range(0, 300).Select(_ => run.Next(progress: 0.2, clockStep: 0)));
        var resumed = PushAll(deriver, run.Drive(toProgress: 0.3, splitAt: 0.25, splitSeconds: 61));

        Assert.Empty(paused);
        Assert.Equal(61_000, Assert.IsType<SplitCrossed>(Assert.Single(resumed)).DurationMs);
    }

    [Fact]
    public void A_run_first_seen_already_finished_reports_no_finish()
    {
        var run = new SyntheticRun(previousSplit: 0);
        var deriver = new StageEventDeriver();

        var events = PushAll(deriver, new[] { run.Next(progress: 1.0001, status: 1), run.Next(progress: 1.0002, status: 1) });

        Assert.IsType<StageStarted>(Assert.Single(events));
    }

    [Fact]
    public void Other_game_modes_and_shakedowns_start_runs_the_tower_does_not_follow()
    {
        var deriver = new StageEventDeriver();
        var timeTrial = new SyntheticRun(previousSplit: 0, gameMode: 3).Next(progress: 0);
        var shakedown = new SyntheticRun(previousSplit: 0, shakedown: true, session: 2).Next(progress: 0);

        var first = (StageStarted)deriver.Push(timeTrial).Single();
        var second = (StageStarted)deriver.Push(shakedown).Single();

        Assert.False(first.IsClubStage);
        Assert.False(second.IsClubStage);
    }
}

/// <summary>Builds made-up samples: one packet every 1/60 s, progress moving evenly unless told otherwise.</summary>
internal sealed class SyntheticRun
{
    private static long s_nextPacket = 1;
    private readonly int _gameMode;
    private readonly bool _shakedown;
    private readonly int _routeId;
    private long _session;
    private double _clock;
    private double _progress;
    private double _previousSplit;

    public SyntheticRun(double previousSplit, int gameMode = 7, bool shakedown = false, long session = 1, int routeId = 95)
    {
        _previousSplit = previousSplit;
        _gameMode = gameMode;
        _shakedown = shakedown;
        _session = session;
        _routeId = routeId;
        // The game's first packet of a run has the stage clock at zero.
        _clock = -1.0 / 60;
    }

    public double Clock => _clock;

    public TelemetrySample Next(double progress, double? previousSplit = null, int status = 0, double clockStep = 1.0 / 60,
        double? resultTime = null)
    {
        _clock += clockStep;
        _progress = progress;
        if (previousSplit != null)
            _previousSplit = previousSplit.Value;
        return new TelemetrySample
        {
            SessionStartUid = _session,
            PacketUid = Interlocked.Increment(ref s_nextPacket),
            GameMode = _gameMode,
            Shakedown = _shakedown,
            RouteId = _routeId,
            VehicleClassId = 21,
            StageCurrentTime = Math.Round(_clock, 3),
            StageProgress = progress,
            StagePreviousSplitTime = _previousSplit,
            StageResultStatus = status,
            StageResultTime = resultTime ?? Math.Round(_clock, 3),
        };
    }

    /// <summary>
    /// Samples moving progress up to <paramref name="toProgress"/> in steps of 0.001. When <paramref name="splitAt"/>
    /// is passed, the split time changes to <paramref name="splitSeconds"/> one packet after the crossing, as in the recording.
    /// </summary>
    public IEnumerable<TelemetrySample> Drive(double toProgress, double? splitAt = null, double splitSeconds = 0, int status = 0)
    {
        var crossedAt = -1;
        var i = 0;
        for (var p = _progress + 0.001; p <= toProgress + 1e-9; p += 0.001, i++)
        {
            if (splitAt != null && crossedAt < 0 && p >= splitAt.Value)
                crossedAt = i;
            yield return Next(p, crossedAt >= 0 && i == crossedAt + 1 ? splitSeconds : (double?)null, status);
        }
    }

    /// <summary>The first sample of a fresh run: the clock back at zero, and a new session id when asked.</summary>
    public TelemetrySample Restart(bool newSession, double? previousSplit = null)
    {
        if (newSession)
            _session++;
        _clock = -1.0 / 60;
        _progress = 0;
        return Next(0, previousSplit);
    }

    /// <summary>The finish packet: progress past 1, the last split's time set, status 1 and the result time.</summary>
    public TelemetrySample Finish(double resultSeconds, double lastSplitSeconds) =>
        Next(1.00005, lastSplitSeconds, status: 1, resultTime: resultSeconds);
}
