using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Updates;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class LauncherSelfUpdaterTests
{
    [Fact]
    public async Task DownloadsAnUpdateAndAnnouncesIt()
    {
        var packages = new FakePackageManager { AvailableVersion = "0.6.0" };
        var updater = new LauncherSelfUpdater(packages, new RecordingLauncherLog());
        var announcements = 0;

        updater.ReadyVersionChanged += (_, _) => announcements++;

        await updater.CheckAsync(downloadUpdates: true, CancellationToken.None);
        await updater.CheckAsync(downloadUpdates: true, CancellationToken.None);

        Assert.Equal(("0.6.0", 1, 1, 1), (updater.ReadyVersion, announcements, packages.Checks, packages.Downloads));
    }

    [Fact]
    public async Task OnlyReportsAnUpdateWhenDownloadsAreOff()
    {
        var packages = new FakePackageManager { AvailableVersion = "0.6.0" };
        var log = new RecordingLauncherLog();
        var updater = new LauncherSelfUpdater(packages, log);

        await updater.CheckAsync(downloadUpdates: false, CancellationToken.None);

        Assert.Equal((null, 0), (updater.ReadyVersion, packages.Downloads));
        Assert.Equal(
            new[] { "Launcher 0.6.0 is available. Choose Check for updates in the tray menu to download it." },
            log.Infos);
    }

    [Fact]
    public async Task SkipsInstallationsTheInstallerDidntMake()
    {
        var packages = new FakePackageManager { AvailableVersion = "0.6.0", IsInstalled = false };
        var log = new RecordingLauncherLog();
        var updater = new LauncherSelfUpdater(packages, log);

        await updater.CheckAsync(downloadUpdates: true, CancellationToken.None);
        await updater.CheckAsync(downloadUpdates: true, CancellationToken.None);

        Assert.Equal(0, packages.Checks);
        Assert.Equal(
            new[]
            {
                "This launcher wasn't installed with the Jukebox installer, so it can't update itself. "
                + "Install it from the latest GitHub release to get automatic updates.",
            },
            log.Infos);
    }

    [Fact]
    public async Task KeepsRunningWhenTheDownloadFails()
    {
        var packages = new FakePackageManager
        {
            AvailableVersion = "0.6.0",
            DownloadError = new System.Net.Http.HttpRequestException("The connection was reset."),
        };
        var log = new RecordingLauncherLog();
        var updater = new LauncherSelfUpdater(packages, log);

        await updater.CheckAsync(downloadUpdates: true, CancellationToken.None);

        Assert.Null(updater.ReadyVersion);
        Assert.Equal(
            new[]
            {
                "Jukebox couldn't update itself to 0.6.0: The connection was reset. "
                + "It will keep running the current version and try again later.",
            },
            log.Errors);
    }

    [Fact]
    public async Task InstallsOnExitAndRestartsOnlyWhenAsked()
    {
        var packages = new FakePackageManager { AvailableVersion = "0.6.0" };
        var updater = new LauncherSelfUpdater(packages, new RecordingLauncherLog());

        updater.ApplyOnExit();

        await updater.CheckAsync(downloadUpdates: true, CancellationToken.None);

        updater.ApplyOnExit();
        updater.RestartAfterExit();
        updater.ApplyOnExit();

        Assert.Equal(new[] { false, true }, packages.Applied);
    }

    private sealed class FakePackageManager : ILauncherPackageManager
    {
        public List<bool> Applied { get; } = new();

        public string? AvailableVersion { get; init; }

        public int Checks { get; private set; }

        public Exception? DownloadError { get; init; }

        public int Downloads { get; private set; }

        public bool IsInstalled { get; init; } = true;

        public void ApplyAfterExit(bool restart) => Applied.Add(restart);

        public Task DownloadAsync(CancellationToken cancellationToken)
        {
            Downloads++;

            return DownloadError is null ? Task.CompletedTask : Task.FromException(DownloadError);
        }

        public Task<string?> FindUpdateAsync(CancellationToken cancellationToken)
        {
            Checks++;

            return Task.FromResult(AvailableVersion);
        }
    }
}
