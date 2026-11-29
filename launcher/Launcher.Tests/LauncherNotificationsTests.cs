using Jukebox.Launcher.Notifications;
using Jukebox.Launcher.Server;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class LauncherNotificationsTests
{
    [Fact]
    public void TellsTheUserOnceWhenTheServerStopsWorking()
    {
        var notifier = new FakeNotifier();
        var processManager = new FakeServerProcessManager(ServerProcessState.Running, string.Empty);
        using var notifications = new LauncherNotifications(notifier, processManager, null);

        processManager.Raise(ServerProcessState.Failed, "The server crashed. Choose Restart server to try again.");
        processManager.Raise(ServerProcessState.Failed, "Still broken.");

        Assert.Equal(
            new[] { ("Jukebox stopped working", "The server crashed. Choose Restart server to try again.") },
            notifier.Shown);
    }

    [Fact]
    public void ReportsFinishedUpdates()
    {
        var notifier = new FakeNotifier();
        var scheduler = new FakeUpdateScheduler();
        using var notifications = new LauncherNotifications(notifier, null, scheduler);

        scheduler.Finish(new ServerUpdateResult(ServerUpdateOutcome.Updated, "0.5.0", null));
        scheduler.Finish(new ServerUpdateResult(ServerUpdateOutcome.Updated, "0.5.1", null, "0.5.0"));
        scheduler.Finish(new ServerUpdateResult(ServerUpdateOutcome.RolledBack, "0.5.0", "0.5.1 didn't start."));
        scheduler.Finish(new ServerUpdateResult(ServerUpdateOutcome.Failed, null, "The download failed."));
        scheduler.Finish(new ServerUpdateResult(ServerUpdateOutcome.UpToDate, "0.5.0", null));

        Assert.Equal(
            new[]
            {
                ("Jukebox is installed", "Server 0.5.0 is installed and starting."),
                ("Jukebox updated", "The server was updated from 0.5.0 to 0.5.1."),
                ("Jukebox went back to the previous version", "0.5.1 didn't start."),
                ("Jukebox couldn't update", "The download failed."),
            },
            notifier.Shown);
    }

    [Fact]
    public void StopsListeningWhenDisposed()
    {
        var notifier = new FakeNotifier();
        var processManager = new FakeServerProcessManager(ServerProcessState.Running, string.Empty);
        var scheduler = new FakeUpdateScheduler();
        var notifications = new LauncherNotifications(notifier, processManager, scheduler);

        notifications.Dispose();
        processManager.Raise(ServerProcessState.Failed, "The server crashed.");
        scheduler.Finish(new ServerUpdateResult(ServerUpdateOutcome.Failed, null, "The download failed."));

        Assert.Empty(notifier.Shown);
    }
}
