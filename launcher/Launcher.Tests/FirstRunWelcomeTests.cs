using Jukebox.Launcher.Notifications;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Settings;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class FirstRunWelcomeTests
{
    [Fact]
    public void OpensTheBrowserTheFirstTimeTheServerRuns()
    {
        var processManager = new FakeServerProcessManager(ServerProcessState.Starting, string.Empty);
        var settings = new MemorySettingsStore(LauncherSettings.Default with { Port = 2001 });
        var shell = new FakeDesktopShell();
        using var welcome = new FirstRunWelcome(processManager, settings, shell, new RecordingLauncherLog());

        processManager.Raise(ServerProcessState.Running, string.Empty);
        processManager.Raise(ServerProcessState.Restarting, string.Empty);
        processManager.Raise(ServerProcessState.Running, string.Empty);

        Assert.Equal(new[] { "http://localhost:2001" }, shell.OpenedUrls);
        Assert.Equal(LauncherSettings.Default with { HasOpenedBrowser = true, Port = 2001 }, settings.Current);
    }

    [Fact]
    public void OpensTheBrowserWhenTheServerIsAlreadyRunning()
    {
        var processManager = new FakeServerProcessManager(ServerProcessState.Running, string.Empty);
        var shell = new FakeDesktopShell();
        using var welcome = new FirstRunWelcome(
            processManager,
            new MemorySettingsStore(LauncherSettings.Default),
            shell,
            new RecordingLauncherLog());

        Assert.Equal(new[] { "http://localhost:1990" }, shell.OpenedUrls);
    }

    [Fact]
    public void StaysQuietAfterTheFirstRun()
    {
        var processManager = new FakeServerProcessManager(ServerProcessState.Starting, string.Empty);
        var shell = new FakeDesktopShell();
        using var welcome = new FirstRunWelcome(
            processManager,
            new MemorySettingsStore(LauncherSettings.Default with { HasOpenedBrowser = true }),
            shell,
            new RecordingLauncherLog());

        processManager.Raise(ServerProcessState.Running, string.Empty);

        Assert.Empty(shell.OpenedUrls);
    }
}
