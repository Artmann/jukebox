using System;
using Avalonia.Headless.XUnit;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Settings;
using Jukebox.Launcher.Updates;
using Jukebox.Launcher.ViewModels;
using Moq;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class StatusViewModelTests
{
    private static readonly DateTimeOffset now = new(2026, 11, 29, 14, 0, 0, TimeSpan.Zero);

    [AvaloniaFact]
    public void ShowsTheServerStateAndAddresses()
    {
        using var viewModel = new StatusViewModel("0.4.0", new StatusSources
        {
            LanAddresses = new FakeLanAddressProvider("192.168.1.20"),
            ProcessManager = new FakeServerProcessManager(ServerProcessState.Running, string.Empty),
            Settings = new MemorySettingsStore(LauncherSettings.Default),
        });

        Assert.Equal(
            new
            {
                Headline = "Running on port 1990",
                HasDetail = false,
                HasLanAddress = true,
                LanAddress = "http://192.168.1.20:1990",
                LocalAddress = "http://localhost:1990",
            },
            new
            {
                viewModel.Headline,
                viewModel.HasDetail,
                viewModel.HasLanAddress,
                viewModel.LanAddress,
                viewModel.LocalAddress,
            });
        Assert.NotNull(viewModel.LanQrCode);
    }

    [AvaloniaFact]
    public void FollowsTheServerState()
    {
        var processManager = new FakeServerProcessManager(ServerProcessState.Starting, string.Empty);
        using var viewModel = new StatusViewModel("0.4.0", new StatusSources { ProcessManager = processManager });

        processManager.Raise(ServerProcessState.Failed, "Port 1990 is in use.");

        Assert.Equal(("Not running", "Port 1990 is in use.", true), (viewModel.Headline, viewModel.Detail, viewModel.HasDetail));
    }

    [AvaloniaFact]
    public void HidesTheNetworkAddressWithoutANetwork()
    {
        using var viewModel = new StatusViewModel("0.4.0", new StatusSources
        {
            LanAddresses = new FakeLanAddressProvider(null),
        });

        Assert.Equal((false, string.Empty), (viewModel.HasLanAddress, viewModel.LanAddress));
        Assert.Null(viewModel.LanQrCode);
    }

    [AvaloniaFact]
    public void ShowsVersionsAndTheLastCheck()
    {
        var statusBus = new UpdateStatusBus();

        statusBus.SetLastChecked(now.AddHours(-1));
        statusBus.SetLatestServer(new LatestRelease("v0.5.1", "0.5.1", Array.Empty<ReleaseAsset>()));

        var installation = new Mock<IServerInstallation>();

        installation.Setup(target => target.GetInstalled()).Returns(new InstalledServer("0.5.0", "v0.5.0", now));

        using var viewModel = new StatusViewModel("0.4.0", new StatusSources
        {
            Now = () => now,
            ServerInstallation = installation.Object,
            StatusBus = statusBus,
        });

        var lastChecked = now.AddHours(-1).ToLocalTime();

        Assert.Equal(
            new
            {
                HasLauncherUpdate = false,
                LastCheckedDisplay = lastChecked.Date == now.ToLocalTime().Date
                    ? $"Last checked for updates today at {lastChecked:HH:mm}"
                    : $"Last checked for updates on {lastChecked:d MMM} at {lastChecked:HH:mm}",
                LauncherInstalledDisplay = "Launcher 0.4.0",
                ServerInstalledDisplay = "Server 0.5.0",
                ServerLatestDisplay = "latest 0.5.1",
            },
            new
            {
                viewModel.HasLauncherUpdate,
                viewModel.LastCheckedDisplay,
                viewModel.LauncherInstalledDisplay,
                viewModel.ServerInstalledDisplay,
                viewModel.ServerLatestDisplay,
            });
    }

    [AvaloniaFact]
    public void SaysWhenUpdatesWereNeverChecked()
    {
        using var viewModel = new StatusViewModel("0.4.0", new StatusSources { StatusBus = new UpdateStatusBus() });

        Assert.Equal(
            ("Not checked for updates yet", "Server not installed"),
            (viewModel.LastCheckedDisplay, viewModel.ServerInstalledDisplay));
    }

    [AvaloniaFact]
    public void SavesTheCheckBoxesRightAway()
    {
        var settings = new MemorySettingsStore(LauncherSettings.Default);
        using var viewModel = new StatusViewModel("0.4.0", new StatusSources { Settings = settings });

        viewModel.AutomaticUpdates = false;
        viewModel.StartAtLogin = false;

        Assert.Equal(LauncherSettings.Default with { AutomaticUpdates = false, StartAtLogin = false }, settings.Current);
    }

    [AvaloniaFact]
    public void PicksUpSettingsChangedElsewhere()
    {
        var settings = new MemorySettingsStore(LauncherSettings.Default);
        using var viewModel = new StatusViewModel("0.4.0", new StatusSources
        {
            LanAddresses = new FakeLanAddressProvider("192.168.1.20"),
            Settings = settings,
        });

        settings.Save(LauncherSettings.Default with { Port = 2001, StartAtLogin = false });

        Assert.Equal(
            (false, "http://192.168.1.20:2001", "http://localhost:2001"),
            (viewModel.StartAtLogin, viewModel.LanAddress, viewModel.LocalAddress));
    }

    [AvaloniaFact]
    public void SavesAValidPort()
    {
        var settings = new MemorySettingsStore(LauncherSettings.Default);
        using var viewModel = new StatusViewModel("0.4.0", new StatusSources { Settings = settings });

        viewModel.PortText = " 2001 ";
        viewModel.SavePortCommand.Execute(null);

        Assert.Equal(LauncherSettings.Default with { Port = 2001 }, settings.Current);
        Assert.Equal("Saved. Jukebox is restarting on port 2001.", viewModel.SettingsMessage);
    }

    [AvaloniaFact]
    public void RejectsAnInvalidPort()
    {
        var settings = new MemorySettingsStore(LauncherSettings.Default);
        using var viewModel = new StatusViewModel("0.4.0", new StatusSources { Settings = settings });

        viewModel.PortText = "80";
        viewModel.SavePortCommand.Execute(null);

        Assert.Equal(LauncherSettings.Default, settings.Current);
        Assert.Equal("The port must be a number between 1024 and 65535. 1990 is the default.", viewModel.SettingsMessage);

        viewModel.PortText = "abc";

        Assert.Equal(string.Empty, viewModel.SettingsMessage);

        viewModel.SavePortCommand.Execute(null);

        Assert.Equal(
            "\"abc\" isn't a port number. Enter a number between 1024 and 65535, for example 1990.",
            viewModel.SettingsMessage);
    }

    [AvaloniaFact]
    public void SaysWhenThePortIsUnchanged()
    {
        using var viewModel = new StatusViewModel("0.4.0", new StatusSources
        {
            Settings = new MemorySettingsStore(LauncherSettings.Default),
        });

        viewModel.SavePortCommand.Execute(null);

        Assert.Equal("Jukebox already uses port 1990.", viewModel.SettingsMessage);
    }

    [AvaloniaFact]
    public void ExplainsASettingsFileThatCantBeWritten()
    {
        var settings = new Mock<ILauncherSettingsStore>();

        settings.SetupGet(target => target.Current).Returns(LauncherSettings.Default);
        settings
            .Setup(target => target.Save(It.IsAny<LauncherSettings>()))
            .Throws(new UnauthorizedAccessException("Access to settings.json is denied."));

        using var viewModel = new StatusViewModel("0.4.0", new StatusSources { Settings = settings.Object });

        viewModel.PortText = "2001";
        viewModel.SavePortCommand.Execute(null);

        Assert.Equal(
            "Couldn't save the settings: Access to settings.json is denied. "
            + "Check that you can write to the Jukebox folder, then try again.",
            viewModel.SettingsMessage);
    }

    [AvaloniaFact]
    public void ReportsWhetherCopyingWorked()
    {
        var actions = new Mock<ILauncherActions>();

        actions.Setup(target => target.CopyText("http://localhost:1990")).Returns(true);

        using var viewModel = new StatusViewModel("0.4.0", new StatusSources
        {
            Actions = actions.Object,
            LanAddresses = new FakeLanAddressProvider("192.168.1.20"),
        });

        viewModel.CopyLocalAddressCommand.Execute(null);

        Assert.Equal("Copied http://localhost:1990.", viewModel.AddressMessage);

        viewModel.CopyLanAddressCommand.Execute(null);

        Assert.Equal("Couldn't copy the address. Select it and copy it yourself.", viewModel.AddressMessage);
    }

    [AvaloniaFact]
    public void OffersALauncherRestartWhenAnUpdateIsReady()
    {
        var selfUpdater = new Mock<ILauncherSelfUpdater>();

        selfUpdater.SetupGet(target => target.ReadyVersion).Returns("0.6.0");

        using var viewModel = new StatusViewModel("0.4.0", new StatusSources { SelfUpdater = selfUpdater.Object });

        Assert.Equal((true, "update 0.6.0 ready"), (viewModel.HasLauncherUpdate, viewModel.LauncherLatestDisplay));
    }
}
