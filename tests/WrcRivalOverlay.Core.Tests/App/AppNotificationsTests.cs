using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.Core.Tests.App;

public sealed class AppNotificationsTests
{
    private readonly FakeNotifier _notifier = new();
    private bool _trayNoticeShown;
    private int _marks;

    private AppNotifications Notifications() => new(_notifier, () => _trayNoticeShown, () =>
    {
        _trayNoticeShown = true;
        _marks++;
    }, _ => { });

    [Fact]
    public void The_first_minimise_says_once_that_the_app_keeps_running_in_the_tray()
    {
        var notifications = Notifications();

        notifications.EnteredTray();
        notifications.LeftTray();
        notifications.EnteredTray();

        var note = Assert.Single(_notifier.Shown);
        Assert.Equal("WRC rival tower is still running", note.Title);
        Assert.Equal("It keeps serving the tower from the tray. Click the icon to open it.", note.Text);
        Assert.Null(note.Page);
        Assert.Equal(1, _marks);
    }

    [Fact]
    public void Once_stored_the_tray_notice_never_shows_again_after_a_restart()
    {
        _trayNoticeShown = true;

        Notifications().EnteredTray();

        Assert.Empty(_notifier.Shown);
    }

    [Fact]
    public void Sign_in_again_shows_at_once_while_the_app_sits_in_the_tray()
    {
        _trayNoticeShown = true;
        var notifications = Notifications();
        notifications.EnteredTray();

        notifications.SignInNeeded(SignInSession.NotificationTitle, "Open WRC rival tower and use Sign in to RaceNet. Because.");

        var note = Assert.Single(_notifier.Shown);
        Assert.Equal("WRC rival tower: sign in to RaceNet", note.Title);
        Assert.Equal("Open WRC rival tower and use Sign in to RaceNet. Because.", note.Text);
    }

    [Fact]
    public void Sign_in_again_with_the_window_open_waits_until_the_app_goes_to_the_tray()
    {
        _trayNoticeShown = true;
        var notifications = Notifications();

        notifications.SignInNeeded("title", "text");
        Assert.Empty(_notifier.Shown);

        notifications.EnteredTray();
        Assert.Equal("text", Assert.Single(_notifier.Shown).Text);

        // Shown once: a later trip to the tray does not repeat it.
        notifications.LeftTray();
        notifications.EnteredTray();
        Assert.Single(_notifier.Shown);
    }

    [Fact]
    public void Sign_in_again_held_back_is_dropped_once_the_Driver_signed_in()
    {
        _trayNoticeShown = true;
        var notifications = Notifications();
        notifications.SignInNeeded("title", "text");

        notifications.SignInSettled();
        notifications.EnteredTray();

        Assert.Empty(_notifier.Shown);
    }

    [Fact]
    public void The_first_minimise_and_a_held_sign_in_both_show()
    {
        var notifications = Notifications();
        notifications.SignInNeeded("title", "text");

        notifications.EnteredTray();

        Assert.Equal(new[] { "WRC rival tower is still running", "title" }, _notifier.Shown.Select(n => n.Title));
    }

    [Fact]
    public async Task Storing_the_tray_notice_runs_with_no_lock_held()
    {
        AppNotifications? notifications = null;
        Task? other = null;
        notifications = new AppNotifications(_notifier, () => false, () =>
        {
            // Another thread that needs the notifications' lock, as the sign-in session's line does.
            other = Task.Run(() => notifications!.SignInSettled());
            other.Wait(TimeSpan.FromSeconds(2));
        }, _ => { });

        notifications.EnteredTray();

        Assert.True(other!.IsCompleted, "The notifications' lock was held while app.json was told.");
        await other;
    }

    [Fact]
    public async Task Two_threads_entering_the_tray_at_once_store_and_show_the_notice_once()
    {
        var marks = 0;
        var notifications = new AppNotifications(_notifier, () => Volatile.Read(ref marks) > 0, () => Interlocked.Increment(ref marks), _ => { });

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(notifications.EnteredTray)));

        Assert.Equal(1, marks);
        Assert.Single(_notifier.Shown);
    }

    [Fact]
    public void A_new_release_shows_the_plugins_notice_and_opens_its_page()
    {
        var release = PluginRelease.FromTag("v1.3.0")!;

        Notifications().UpdateFound(release);

        var note = Assert.Single(_notifier.Shown);
        Assert.Equal("WRC rival tower v1.3.0 is out", note.Title);
        Assert.Equal(UpdateChecker.NoticeText, note.Text);
        Assert.Equal(release.Page, note.Page);
    }

    [Fact]
    public void A_notifier_that_throws_is_logged_and_not_passed_on()
    {
        var log = new List<string>();
        _notifier.Throw = true;
        var notifications = new AppNotifications(_notifier, () => false, () => { }, log.Add);

        notifications.EnteredTray();

        Assert.StartsWith("Notification: failed: ", Assert.Single(log), StringComparison.Ordinal);
    }

    internal sealed class FakeNotifier : IAppNotifier
    {
        public List<(string Title, string Text, Uri? Page)> Shown { get; } = new();

        public bool Throw { get; set; }

        public void Show(string title, string text, Uri? page)
        {
            if (Throw)
                throw new InvalidOperationException("no tray");
            lock (Shown)
                Shown.Add((title, text, page));
        }
    }
}
