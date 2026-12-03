using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

public class RenewalScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Nothing_is_due_before_the_first_renewal()
    {
        var schedule = new RenewalSchedule();
        Assert.Null(schedule.NextAt);
        Assert.False(schedule.IsDue(Now.AddYears(1)));
    }

    [Fact]
    public void Renews_every_three_hours_well_inside_both_lifetimes()
    {
        var schedule = new RenewalSchedule();
        schedule.Renewed(Now, Now.AddHours(24));

        Assert.Equal(Now.AddHours(3), schedule.NextAt);
        Assert.False(schedule.IsDue(Now.AddHours(3).AddSeconds(-1)));
        Assert.True(schedule.IsDue(Now.AddHours(3)));
    }

    [Fact]
    public void A_refresh_token_close_to_its_end_is_renewed_an_hour_before_it()
    {
        var schedule = new RenewalSchedule();
        schedule.Renewed(Now, Now.AddHours(2));
        Assert.Equal(Now.AddHours(1), schedule.NextAt);

        schedule.Renewed(Now, Now.AddMinutes(30));
        Assert.Equal(Now.AddMinutes(1), schedule.NextAt);
    }

    [Fact]
    public void Failures_back_off_to_every_quarter_hour_and_a_good_renewal_resets_them()
    {
        var schedule = new RenewalSchedule();
        var waits = Enumerable.Range(0, 7).Select(_ => schedule.Failed(Now).TotalMinutes).ToArray();

        Assert.Equal(new double[] { 1, 2, 5, 10, 15, 15, 15 }, waits);
        Assert.Equal(Now.AddMinutes(15), schedule.NextAt);
        Assert.Equal(7, schedule.Failures);

        schedule.Renewed(Now, null);
        Assert.Equal(0, schedule.Failures);
        Assert.Equal(1, schedule.Failed(Now).TotalMinutes);
    }

    [Fact]
    public void Stopping_plans_nothing()
    {
        var schedule = new RenewalSchedule();
        schedule.Renewed(Now, null);
        schedule.Stop();
        Assert.Null(schedule.NextAt);
        Assert.False(schedule.IsDue(Now.AddDays(1)));
    }
}
