using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless.XUnit;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Settings;
using Jukebox.Launcher.ViewModels;
using Jukebox.Launcher.Views;
using Moq;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class LauncherActionsTests
{
    [Fact]
    public void CopyLanAddressCopiesTheAddressAndSaysWhereToOpenIt()
    {
        var notifier = new FakeNotifier();
        var shell = new FakeDesktopShell();
        var actions = BuildActions(new LauncherActionsDependencies
        {
            LanAddresses = new FakeLanAddressProvider("192.168.1.20"),
            Notifier = notifier,
            Settings = new MemorySettingsStore(LauncherSettings.Default with { Port = 2001 }),
            Shell = shell,
        });

        var copied = actions.CopyLanAddress();

        Assert.True(copied);
        Assert.Equal(new[] { "http://192.168.1.20:2001" }, shell.Copied);
        Assert.Equal(
            new[] { ("Address copied", "Open http://192.168.1.20:2001 on a phone, TV or computer on the same network.") },
            notifier.Shown);
    }

    [Fact]
    public void CopyLanAddressFailsWithoutANetwork()
    {
        var notifier = new FakeNotifier();
        var shell = new FakeDesktopShell();
        var actions = BuildActions(new LauncherActionsDependencies
        {
            LanAddresses = new FakeLanAddressProvider(null),
            Notifier = notifier,
            Shell = shell,
        });

        var copied = actions.CopyLanAddress();

        Assert.False(copied);
        Assert.Empty(shell.Copied);
        Assert.Empty(notifier.Shown);
    }

    [Fact]
    public void OpenJukeboxOpensTheBrowserWhenTheServerIsRunning()
    {
        var shell = new FakeDesktopShell();
        var actions = BuildActions(new LauncherActionsDependencies
        {
            ProcessManager = new FakeServerProcessManager(ServerProcessState.Running, string.Empty),
            Settings = new MemorySettingsStore(LauncherSettings.Default),
            Shell = shell,
        });

        actions.OpenJukebox();

        Assert.Equal(new[] { "http://localhost:1990" }, shell.OpenedUrls);
    }

    [AvaloniaFact]
    public void OpenJukeboxShowsTheStatusWindowWhenTheServerIsDown()
    {
        var shell = new FakeDesktopShell();
        var actions = BuildActions(new LauncherActionsDependencies
        {
            ProcessManager = new FakeServerProcessManager(ServerProcessState.Failed, "The server crashed."),
            Shell = shell,
        });

        actions.OpenJukebox();

        var window = actions.ShowStatus();

        Assert.Empty(shell.OpenedUrls);
        Assert.Equal("Not running", ((StatusViewModel)window.DataContext!).Headline);

        window.Close();
    }

    [Fact]
    public void OpenLogsFolderOpensTheLogsDirectory()
    {
        var shell = new FakeDesktopShell();
        var actions = BuildActions(new LauncherActionsDependencies
        {
            LogsDirectory = "C:/Jukebox/logs",
            Shell = shell,
        });

        actions.OpenLogsFolder();

        Assert.Equal(new[] { "C:/Jukebox/logs" }, shell.OpenedFolders);
    }

    [Fact]
    public void QuitInvokesLifetimeShutdown()
    {
        var lifetime = new Mock<IClassicDesktopStyleApplicationLifetime>();
        var actions = new LauncherActions(lifetime.Object, BuildVersionProvider("1.0.0"));

        actions.Quit();

        lifetime.Verify(target => target.Shutdown(0), Times.Once);
    }

    [Fact]
    public async System.Threading.Tasks.Task RestartServerRestartsTheProcess()
    {
        var processManager = new FakeServerProcessManager(ServerProcessState.Running, string.Empty);
        var actions = BuildActions(new LauncherActionsDependencies { ProcessManager = processManager });

        await actions.RestartServer();

        Assert.Equal(1, processManager.Restarts);
    }

    [AvaloniaFact]
    public void ShowStatusOpensOneStatusWindow()
    {
        var actions = new LauncherActions(
            new Mock<IClassicDesktopStyleApplicationLifetime>().Object,
            BuildVersionProvider("7.7.7"));

        var window = actions.ShowStatus();
        var again = actions.ShowStatus();

        Assert.IsType<StatusWindow>(window);
        Assert.Same(window, again);
        Assert.Equal("Jukebox", window.Title);
        Assert.Equal("Launcher 7.7.7", ((StatusViewModel)window.DataContext!).LauncherInstalledDisplay);

        window.Close();

        Assert.NotSame(window, actions.ShowStatus());
    }

    [Fact]
    public void ToggleStartAtLoginFlipsTheSavedSetting()
    {
        var settings = new MemorySettingsStore(LauncherSettings.Default);
        var actions = BuildActions(new LauncherActionsDependencies { Settings = settings });

        actions.ToggleStartAtLogin();

        Assert.Equal(LauncherSettings.Default with { StartAtLogin = false }, settings.Current);

        actions.ToggleStartAtLogin();

        Assert.Equal(LauncherSettings.Default, settings.Current);
    }

    private static LauncherActions BuildActions(LauncherActionsDependencies dependencies) => new(
        new Mock<IClassicDesktopStyleApplicationLifetime>().Object,
        BuildVersionProvider("1.0.0"),
        dependencies);

    private static IVersionProvider BuildVersionProvider(string version)
    {
        var versionProvider = new Mock<IVersionProvider>();

        versionProvider.SetupGet(provider => provider.Current).Returns(version);

        return versionProvider.Object;
    }
}
