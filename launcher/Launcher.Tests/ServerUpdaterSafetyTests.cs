using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Updates;
using Xunit;

namespace Jukebox.Launcher.Tests;

// Covers what keeps an update from breaking a working server: checksums,
// keeping the previous version, rollback, skipping bad versions and waiting
// for playback to stop.
public class ServerUpdaterSafetyTests
{
    private const string ArchiveName = "jukebox-media-server-windows-x64.zip";

    [Fact]
    public async Task InstallsWhenTheChecksumMatches()
    {
        using var workspace = new UpdaterWorkspace();
        var archive = workspace.BuildArchive("0.5.1");

        workspace.PublishRelease("0.5.1", archive, $"{ChecksumFile.ComputeSha256(archive)}  {ArchiveName}\n");

        var result = await workspace.BuildUpdater().UpdateIfNewerAsync(CancellationToken.None);

        Assert.Equal(
            new ServerUpdateResult(ServerUpdateOutcome.Updated, "0.5.1", "Server installed at 0.5.1."),
            result);
    }

    [Fact]
    public async Task RefusesAnArchiveThatDoesNotMatchItsChecksum()
    {
        using var workspace = new UpdaterWorkspace();
        var archive = workspace.BuildArchive("0.5.1");

        workspace.Install("0.5.0");
        workspace.PublishRelease("0.5.1", archive, $"{new string('0', 64)} *{ArchiveName}\n");

        var result = await workspace.BuildUpdater().UpdateIfNewerAsync(CancellationToken.None);

        var message = "The downloaded update for 0.5.1 was damaged and wasn't installed. "
            + "Jukebox will try again in 6 hours, or you can click Check for updates.";

        Assert.Equal(new ServerUpdateResult(ServerUpdateOutcome.Failed, "0.5.1", message), result);
        Assert.Equal(message, workspace.StatusBus.Status);
        Assert.Equal("0.5.0", workspace.Installation.GetInstalled()?.Version);
        Assert.Equal(0, workspace.Gate.StopCallCount);
    }

    [Fact]
    public async Task RefusesAnArchiveMissingFromTheChecksumFile()
    {
        using var workspace = new UpdaterWorkspace();
        var archive = workspace.BuildArchive("0.5.1");

        workspace.PublishRelease("0.5.1", archive, $"{new string('a', 64)}  some-other-file.zip\n");

        var result = await workspace.BuildUpdater().UpdateIfNewerAsync(CancellationToken.None);

        Assert.Equal(ServerUpdateOutcome.Failed, result.Outcome);
        Assert.Null(workspace.Installation.GetInstalled());
    }

    [Fact]
    public async Task KeepsThePreviousVersionNextToTheNewOne()
    {
        using var workspace = new UpdaterWorkspace();

        workspace.Install("0.5.0");
        workspace.PublishRelease("0.5.1", workspace.BuildArchive("0.5.1"));

        var result = await workspace.BuildUpdater().UpdateIfNewerAsync(CancellationToken.None);

        Assert.Equal(
            new ServerUpdateResult(ServerUpdateOutcome.Updated, "0.5.1", "Server updated to 0.5.1.", "0.5.0"),
            result);
        Assert.Equal(
            "0.5.0",
            new ServerInstallation(workspace.InstallDirectory + ".previous").GetInstalled()?.Version);
    }

    [Fact]
    public async Task RollsBackToThePreviousVersionAndSkipsTheBadOne()
    {
        using var workspace = new UpdaterWorkspace();

        workspace.Install("0.5.0");
        workspace.PublishRelease("0.5.1", workspace.BuildArchive("0.5.1"));

        var updater = workspace.BuildUpdater();

        await updater.UpdateIfNewerAsync(CancellationToken.None);

        var rollback = await updater.RollBackAsync("0.5.1", CancellationToken.None);
        var message = "Jukebox 0.5.1 wouldn't start, so we went back to 0.5.0. "
            + "We'll skip 0.5.1 until a fix is released.";

        Assert.Equal(new ServerUpdateResult(ServerUpdateOutcome.RolledBack, "0.5.0", message), rollback);
        Assert.Equal("0.5.0", workspace.Installation.GetInstalled()?.Version);
        Assert.False(Directory.Exists(workspace.InstallDirectory + ".previous"));
        Assert.False(Directory.Exists(workspace.InstallDirectory + ".failed"));
        Assert.Equal("0.5.1", workspace.StateStore.Current.SkippedServerVersion);
        Assert.Equal(2, workspace.Gate.StartCallCount);

        var nextCheck = await updater.UpdateIfNewerAsync(CancellationToken.None);

        Assert.Equal(
            new ServerUpdateResult(
                ServerUpdateOutcome.Skipped,
                "0.5.0",
                "Skipping server 0.5.1 because it wouldn't start. "
                + "Jukebox will update when a newer version is released."),
            nextCheck);
    }

    [Fact]
    public async Task ExplainsWhenThereIsNothingToRollBackTo()
    {
        using var workspace = new UpdaterWorkspace();

        workspace.Install("0.5.1");

        var rollback = await workspace.BuildUpdater().RollBackAsync("0.5.1", CancellationToken.None);

        Assert.Equal(
            new ServerUpdateResult(
                ServerUpdateOutcome.Failed,
                "0.5.1",
                "Jukebox 0.5.1 wouldn't start, and there's no earlier version to go back to. "
                + "Check the server log in the logs folder, then choose Restart server from the tray menu."),
            rollback);
        Assert.Equal("0.5.1", workspace.StateStore.Current.SkippedServerVersion);
    }

    [Fact]
    public async Task ReinstallsWhenTheExecutableIsMissing()
    {
        using var workspace = new UpdaterWorkspace();

        workspace.Installation.WriteInstalled(
            new InstalledServer("0.5.1", "jukebox-media-server-v0.5.1", DateTimeOffset.UtcNow));
        workspace.PublishRelease("0.5.1", workspace.BuildArchive("0.5.1"));

        var result = await workspace.BuildUpdater().UpdateIfNewerAsync(CancellationToken.None);

        Assert.Equal(
            new ServerUpdateResult(ServerUpdateOutcome.Updated, "0.5.1", "Server installed at 0.5.1."),
            result);
        Assert.True(File.Exists(Path.Combine(workspace.InstallDirectory, "fake-server.exe")));
        Assert.False(Directory.Exists(workspace.InstallDirectory + ".previous"));
    }

    [Fact]
    public async Task OnlyReportsANewVersionWhenAskedNotToInstall()
    {
        using var workspace = new UpdaterWorkspace();

        workspace.Install("0.5.0");
        workspace.PublishRelease("0.5.1", workspace.BuildArchive("0.5.1"));

        var result = await workspace.BuildUpdater().UpdateIfNewerAsync(installUpdates: false, CancellationToken.None);

        Assert.Equal(
            new ServerUpdateResult(
                ServerUpdateOutcome.UpdateAvailable,
                "0.5.0",
                "Server 0.5.1 is available. Choose Check for updates in the tray menu to install it."),
            result);
        Assert.Equal("0.5.0", workspace.Installation.GetInstalled()?.Version);
    }

    [Fact]
    public async Task WaitsForPlaybackToStopBeforeRestartingTheServer()
    {
        using var workspace = new UpdaterWorkspace();

        workspace.Install("0.5.0");
        workspace.PublishRelease("0.5.1", workspace.BuildArchive("0.5.1"));

        var idleGate = new ManualIdleGate();
        var update = workspace.BuildUpdater(idleGate).UpdateIfNewerAsync(CancellationToken.None);

        await idleGate.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(
            "Server 0.5.1 is ready. It will be installed once nothing has played for 10 minutes, "
            + "so nobody's movie gets interrupted.",
            workspace.StatusBus.Status);
        Assert.Equal(0, workspace.Gate.StopCallCount);

        idleGate.Release.SetResult();

        var result = await update.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(ServerUpdateOutcome.Updated, result.Outcome);
        Assert.Equal(1, workspace.Gate.StopCallCount);
    }

    [Fact]
    public async Task RecordsWhenTheLastCheckRan()
    {
        using var workspace = new UpdaterWorkspace();

        workspace.Install("0.5.1");
        workspace.PublishRelease("0.5.1", workspace.BuildArchive("0.5.1"));

        await workspace.BuildUpdater().UpdateIfNewerAsync(CancellationToken.None);

        Assert.Equal(UpdaterWorkspace.Now, workspace.StatusBus.LastCheckedAt);
        Assert.Equal(new UpdateState { LastCheckedAt = UpdaterWorkspace.Now }, workspace.StateStore.Current);
    }

    private sealed class ManualIdleGate : IPlaybackIdleGate
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WaitUntilIdleAsync(CancellationToken cancellationToken)
        {
            Waiting.TrySetResult();

            return Release.Task;
        }
    }

    private sealed class UpdaterWorkspace : IDisposable
    {
        public static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

        private readonly FakeDownloader downloader = new();
        private readonly TempDirectory directory = new();
        private readonly FakeReleaseClient releaseClient = new();

        public UpdaterWorkspace()
        {
            InstallDirectory = Path.Combine(directory.Path, "server");
            Installation = new ServerInstallation(InstallDirectory);
            StateStore = new JsonUpdateStateStore(
                Path.Combine(directory.Path, "update-state.json"),
                new RecordingLauncherLog());
        }

        public CountingGate Gate { get; } = new();

        public string InstallDirectory { get; }

        public ServerInstallation Installation { get; }

        public JsonUpdateStateStore StateStore { get; }

        public UpdateStatusBus StatusBus { get; } = new();

        public string BuildArchive(string version)
        {
            var source = Path.Combine(directory.Path, $"source-{Guid.NewGuid():N}");

            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "fake-server.exe"), $"server {version}");

            var archive = Path.Combine(directory.Path, $"archive-{Guid.NewGuid():N}.zip");

            ZipFile.CreateFromDirectory(source, archive);

            return archive;
        }

        public ServerUpdater BuildUpdater(IPlaybackIdleGate? idleGate = null) => new(
            releaseClient,
            new PlatformAssetSelector(OSPlatform.Windows, Architecture.X64),
            Installation,
            downloader,
            StatusBus,
            () => Now,
            new ServerUpdaterCollaborators
            {
                ExecutableLocator = new ServerExecutableLocator(Installation, "fake-server.exe"),
                IdleGate = idleGate,
                ProcessGate = Gate,
                StateStore = StateStore,
            });

        public void Dispose() => directory.Dispose();

        public void Install(string version)
        {
            Directory.CreateDirectory(InstallDirectory);
            File.WriteAllText(Path.Combine(InstallDirectory, "fake-server.exe"), $"server {version}");
            Installation.WriteInstalled(
                new InstalledServer(version, $"jukebox-media-server-v{version}", Now));
        }

        public void PublishRelease(string version, string archive, string? checksums = null)
        {
            var assets = new List<ReleaseAsset> { new(ArchiveName, "https://example/archive", 0) };

            downloader.Files["https://example/archive"] = archive;

            if (checksums is not null)
            {
                var checksumPath = Path.Combine(directory.Path, $"sums-{Guid.NewGuid():N}");

                File.WriteAllText(checksumPath, checksums);
                downloader.Files["https://example/sums"] = checksumPath;
                assets.Add(new ReleaseAsset(ChecksumFile.AssetName, "https://example/sums", 0));
            }

            releaseClient.Release = new LatestRelease($"jukebox-media-server-v{version}", version, assets);
        }
    }

    private sealed class CountingGate : IServerProcessGate
    {
        public int StartCallCount { get; private set; }

        public int StopCallCount { get; private set; }

        public Task StartAfterUpdateAsync(CancellationToken cancellationToken)
        {
            StartCallCount++;

            return Task.CompletedTask;
        }

        public Task StopForUpdateAsync(CancellationToken cancellationToken)
        {
            StopCallCount++;

            return Task.CompletedTask;
        }
    }

    private sealed class FakeDownloader : IArchiveDownloader
    {
        public Dictionary<string, string> Files { get; } = new();

        public Task DownloadAsync(
            string url,
            string destinationFilePath,
            IProgress<double>? progress,
            CancellationToken cancellationToken)
        {
            File.Copy(Files[url], destinationFilePath, overwrite: true);

            return Task.CompletedTask;
        }
    }

    private sealed class FakeReleaseClient : IGitHubReleaseClient
    {
        public LatestRelease? Release { get; set; }

        public Task<LatestRelease?> GetLatestServerReleaseAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Release);
    }
}
