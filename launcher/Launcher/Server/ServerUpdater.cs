using System;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Logging;
using Jukebox.Launcher.Updates;

namespace Jukebox.Launcher.Server;

public sealed class ServerUpdater : IServerUpdater
{
    private readonly IArchiveDownloader downloader;
    private readonly IServerExecutableLocator? executableLocator;
    private readonly IPlaybackIdleGate? idleGate;
    private readonly IServerInstallation installation;
    private readonly ILauncherLog log;
    private readonly Func<DateTimeOffset> nowProvider;
    private readonly IPlatformAssetSelector platformSelector;
    private readonly IServerProcessGate? processGate;
    private readonly IGitHubReleaseClient releaseClient;
    private readonly IUpdateStateStore? stateStore;
    private readonly IUpdateStatusBus statusBus;

    public ServerUpdater(
        IGitHubReleaseClient releaseClient,
        IPlatformAssetSelector platformSelector,
        IServerInstallation installation,
        IArchiveDownloader downloader,
        IUpdateStatusBus statusBus,
        IServerProcessGate? processGate = null,
        ILauncherLog? log = null)
        : this(
            releaseClient,
            platformSelector,
            installation,
            downloader,
            statusBus,
            () => DateTimeOffset.UtcNow,
            new ServerUpdaterCollaborators { Log = log, ProcessGate = processGate })
    {
    }

    public ServerUpdater(
        IGitHubReleaseClient releaseClient,
        IPlatformAssetSelector platformSelector,
        IServerInstallation installation,
        IArchiveDownloader downloader,
        IUpdateStatusBus statusBus,
        Func<DateTimeOffset> nowProvider,
        IServerProcessGate? processGate = null,
        ILauncherLog? log = null)
        : this(
            releaseClient,
            platformSelector,
            installation,
            downloader,
            statusBus,
            nowProvider,
            new ServerUpdaterCollaborators { Log = log, ProcessGate = processGate })
    {
    }

    public ServerUpdater(
        IGitHubReleaseClient releaseClient,
        IPlatformAssetSelector platformSelector,
        IServerInstallation installation,
        IArchiveDownloader downloader,
        IUpdateStatusBus statusBus,
        Func<DateTimeOffset> nowProvider,
        ServerUpdaterCollaborators collaborators)
    {
        ArgumentNullException.ThrowIfNull(releaseClient);
        ArgumentNullException.ThrowIfNull(platformSelector);
        ArgumentNullException.ThrowIfNull(installation);
        ArgumentNullException.ThrowIfNull(downloader);
        ArgumentNullException.ThrowIfNull(statusBus);
        ArgumentNullException.ThrowIfNull(nowProvider);
        ArgumentNullException.ThrowIfNull(collaborators);

        this.releaseClient = releaseClient;
        this.platformSelector = platformSelector;
        this.installation = installation;
        this.downloader = downloader;
        this.statusBus = statusBus;
        this.nowProvider = nowProvider;

        executableLocator = collaborators.ExecutableLocator;
        idleGate = collaborators.IdleGate;
        log = collaborators.Log ?? NullLauncherLog.Instance;
        processGate = collaborators.ProcessGate;
        stateStore = collaborators.StateStore;
    }

    public string PreviousDirectory => installation.InstallDirectory + ".previous";

    public async Task<ServerUpdateResult> RollBackAsync(
        string failedVersion,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failedVersion);

        SkipVersion(failedVersion);

        var previous = Directory.Exists(PreviousDirectory)
            ? new ServerInstallation(PreviousDirectory, log).GetInstalled()
            : null;

        if (previous is null)
        {
            var message = $"Jukebox {failedVersion} wouldn't start, and there's no earlier version to go back to. "
                + "Check the server log in the logs folder, then choose Restart server from the tray menu.";

            log.Error(message);
            statusBus.Publish(message);

            return new ServerUpdateResult(ServerUpdateOutcome.Failed, failedVersion, message);
        }

        statusBus.Publish($"Going back to server {previous.Version}…");

        var installDirectory = installation.InstallDirectory;
        var failedDirectory = installDirectory + ".failed";

        try
        {
            if (processGate is not null)
            {
                await processGate.StopForUpdateAsync(cancellationToken).ConfigureAwait(false);
            }

            CleanDirectory(failedDirectory);

            if (Directory.Exists(installDirectory))
            {
                Directory.Move(installDirectory, failedDirectory);
            }

            Directory.Move(PreviousDirectory, installDirectory);
            TryCleanDirectory(failedDirectory);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!Directory.Exists(installDirectory) && Directory.Exists(failedDirectory))
            {
                TryMove(failedDirectory, installDirectory);
            }

            var message = $"Jukebox {failedVersion} wouldn't start, and going back to {previous.Version} "
                + $"failed: {error.Message}. Close any program using the Jukebox folder, then choose "
                + "Restart server from the tray menu.";

            log.Error(message);
            statusBus.Publish(message);

            await StartAfterUpdateAsync().ConfigureAwait(false);

            return new ServerUpdateResult(ServerUpdateOutcome.Failed, failedVersion, message);
        }

        await StartAfterUpdateAsync().ConfigureAwait(false);

        var rolledBackMessage = $"Jukebox {failedVersion} wouldn't start, so we went back to "
            + $"{previous.Version}. We'll skip {failedVersion} until a fix is released.";

        log.Error(rolledBackMessage);
        statusBus.Publish(rolledBackMessage);

        return new ServerUpdateResult(ServerUpdateOutcome.RolledBack, previous.Version, rolledBackMessage);
    }

    public Task<ServerUpdateResult> UpdateIfNewerAsync(CancellationToken cancellationToken) =>
        UpdateIfNewerAsync(installUpdates: true, cancellationToken);

    public async Task<ServerUpdateResult> UpdateIfNewerAsync(
        bool installUpdates,
        CancellationToken cancellationToken)
    {
        statusBus.Publish("Checking for updates…");

        LatestRelease? latest;

        try
        {
            latest = await releaseClient
                .GetLatestServerReleaseAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error)
            when (error is HttpRequestException or TaskCanceledException
                && !cancellationToken.IsCancellationRequested)
        {
            var message = "Couldn't check for updates because GitHub is unreachable. "
                + "We'll try again in 6 hours.";

            log.Info($"{message} {error.Message}");
            statusBus.Publish(message);

            return new ServerUpdateResult(ServerUpdateOutcome.NoNetwork, null, message);
        }

        RecordCheck();

        if (latest is null)
        {
            var message = "No server releases found on GitHub. We'll try again in 6 hours.";

            statusBus.Publish(message);

            return new ServerUpdateResult(ServerUpdateOutcome.Failed, null, message);
        }

        statusBus.SetLatestServer(latest);

        var asset = platformSelector.SelectAsset(latest);

        if (asset is null)
        {
            var message = $"No server build available for this platform ({platformSelector.PlatformDescription}).";

            statusBus.Publish(message);

            return new ServerUpdateResult(ServerUpdateOutcome.NoAssetForPlatform, latest.Version, message);
        }

        var installed = installation.GetInstalled();

        // A version file without its executable means someone or something
        // deleted the server. Reinstall instead of reporting it as current.
        if (installed is not null && executableLocator is not null && executableLocator.Locate() is null)
        {
            log.Error(
                $"Server {installed.Version} is recorded as installed, but its executable is missing "
                + $"from {installation.InstallDirectory}. Reinstalling {latest.Version}.");

            installed = null;
        }

        if (installed is not null && !SemVerComparer.IsNewer(latest.Version, installed.Version))
        {
            var message = $"Server is up to date ({installed.Version}).";

            statusBus.Publish(message);

            return new ServerUpdateResult(ServerUpdateOutcome.UpToDate, installed.Version, message);
        }

        if (installed is not null && string.Equals(
            stateStore?.Current.SkippedServerVersion,
            latest.Version,
            StringComparison.OrdinalIgnoreCase))
        {
            var message = $"Skipping server {latest.Version} because it wouldn't start. "
                + "Jukebox will update when a newer version is released.";

            statusBus.Publish(message);

            return new ServerUpdateResult(ServerUpdateOutcome.Skipped, installed.Version, message);
        }

        if (installed is not null && !installUpdates)
        {
            var message = $"Server {latest.Version} is available. "
                + "Choose Check for updates in the tray menu to install it.";

            statusBus.Publish(message);

            return new ServerUpdateResult(ServerUpdateOutcome.UpdateAvailable, installed.Version, message);
        }

        var actionVerb = installed is null ? "Installing" : "Downloading";

        statusBus.Publish($"{actionVerb} server {latest.Version}…");

        try
        {
            await InstallAsync(latest, asset, installed, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ChecksumMismatchException error)
        {
            var message = $"The downloaded update for {latest.Version} was damaged and wasn't installed. "
                + "Jukebox will try again in 6 hours, or you can click Check for updates.";

            log.Error($"{message} {error.Message}");
            statusBus.Publish(message);

            return new ServerUpdateResult(ServerUpdateOutcome.Failed, latest.Version, message);
        }
        catch (Exception error)
        {
            var message = installed is null
                ? $"Server install failed: {error.Message}. Choose Check for updates in the tray menu to try again."
                : $"Server install failed: {error.Message}. The current version is still installed, and Jukebox will try again in 6 hours.";

            log.Error($"{message} {error}");
            statusBus.Publish(message);

            return new ServerUpdateResult(ServerUpdateOutcome.Failed, latest.Version, message);
        }

        var doneMessage = installed is null
            ? $"Server installed at {latest.Version}."
            : $"Server updated to {latest.Version}.";

        log.Info(doneMessage);
        statusBus.Publish(doneMessage);

        return new ServerUpdateResult(
            ServerUpdateOutcome.Updated,
            latest.Version,
            doneMessage,
            installed?.Version);
    }

    private static void CleanDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static void ExtractArchive(string archivePath, string destinationDirectory)
    {
        if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ZipFile.ExtractToDirectory(archivePath, destinationDirectory, overwriteFiles: true);

            return;
        }

        if (archivePath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
            || archivePath.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
        {
            using var fileStream = File.OpenRead(archivePath);
            using var gzip = new GZipStream(fileStream, CompressionMode.Decompress);

            TarFile.ExtractToDirectory(gzip, destinationDirectory, overwriteFiles: true);

            return;
        }

        throw new NotSupportedException(
            $"Unsupported archive format: {Path.GetFileName(archivePath)}. Expected .zip or .tar.gz.");
    }

    private async Task InstallAsync(
        LatestRelease latest,
        ReleaseAsset asset,
        InstalledServer? installed,
        CancellationToken cancellationToken)
    {
        var installDirectory = installation.InstallDirectory;
        var parent = Path.GetDirectoryName(installDirectory)
            ?? throw new InvalidOperationException(
                $"Install directory has no parent: {installDirectory}.");

        Directory.CreateDirectory(parent);

        var downloadDirectory = installDirectory + ".download";
        var newDirectory = installDirectory + ".new";
        var oldDirectory = installDirectory + ".old";

        CleanDirectory(downloadDirectory);
        CleanDirectory(newDirectory);
        CleanDirectory(oldDirectory);

        Directory.CreateDirectory(downloadDirectory);

        var archivePath = Path.Combine(downloadDirectory, asset.Name);
        var verbForProgress = installed is null ? "Installing" : "Downloading";
        var progress = new Progress<double>(fraction =>
        {
            var percent = (int)Math.Round(fraction * 100);

            statusBus.Publish($"{verbForProgress} server {latest.Version}… {percent}%");
        });

        await downloader
            .DownloadAsync(asset.DownloadUrl, archivePath, progress, cancellationToken)
            .ConfigureAwait(false);

        await VerifyChecksumAsync(latest, asset, archivePath, downloadDirectory, cancellationToken)
            .ConfigureAwait(false);

        statusBus.Publish($"Extracting server {latest.Version}…");

        Directory.CreateDirectory(newDirectory);
        ExtractArchive(archivePath, newDirectory);

        if (installed is not null && idleGate is not null)
        {
            var idle = idleGate.WaitUntilIdleAsync(cancellationToken);

            if (!idle.IsCompleted)
            {
                var waitingMessage = $"Server {latest.Version} is ready. It will be installed once nothing "
                    + "has played for 10 minutes, so nobody's movie gets interrupted.";

                log.Info(waitingMessage);
                statusBus.Publish(waitingMessage);
            }

            await idle.ConfigureAwait(false);
        }

        var gateEngaged = false;

        try
        {
            if (processGate is not null)
            {
                statusBus.Publish($"Restarting server for update to {latest.Version}…");
                gateEngaged = true;

                await processGate.StopForUpdateAsync(cancellationToken).ConfigureAwait(false);
            }

            // The current version becomes server.previous so a broken update
            // can be rolled back. A reinstall over a broken server has
            // nothing worth keeping.
            var keepPrevious = installed is not null;
            var asideDirectory = keepPrevious ? PreviousDirectory : oldDirectory;

            if (Directory.Exists(installDirectory))
            {
                CleanDirectory(asideDirectory);
                Directory.Move(installDirectory, asideDirectory);
            }

            try
            {
                Directory.Move(newDirectory, installDirectory);
            }
            catch
            {
                if (Directory.Exists(asideDirectory))
                {
                    TryMove(asideDirectory, installDirectory);
                }

                throw;
            }

            installation.WriteInstalled(
                new InstalledServer(latest.Version, latest.Tag, nowProvider()));

            CleanDirectory(oldDirectory);
            CleanDirectory(downloadDirectory);
        }
        finally
        {
            if (gateEngaged && !cancellationToken.IsCancellationRequested)
            {
                await StartAfterUpdateAsync().ConfigureAwait(false);
            }
        }
    }

    private void RecordCheck()
    {
        var checkedAt = nowProvider();

        statusBus.SetLastChecked(checkedAt);

        if (stateStore is not null)
        {
            stateStore.Save(stateStore.Current with { LastCheckedAt = checkedAt });
        }
    }

    private void SkipVersion(string version)
    {
        if (stateStore is not null)
        {
            stateStore.Save(stateStore.Current with { SkippedServerVersion = version });
        }
    }

    private async Task StartAfterUpdateAsync()
    {
        if (processGate is null)
        {
            return;
        }

        try
        {
            await processGate.StartAfterUpdateAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            var message = $"Server restart after update failed: {error.Message}. "
                + "Choose Restart server from the tray menu to start it.";

            log.Error(message);
            statusBus.Publish(message);
        }
    }

    private void TryCleanDirectory(string path)
    {
        try
        {
            CleanDirectory(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.Error($"Couldn't delete {path}: {error.Message}. It is safe to delete it yourself.");
        }
    }

    private void TryMove(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.Error($"Could not restore the server install from {from} to {to}: {error.Message}");
        }
    }

    private async Task VerifyChecksumAsync(
        LatestRelease latest,
        ReleaseAsset asset,
        string archivePath,
        string downloadDirectory,
        CancellationToken cancellationToken)
    {
        var checksumAsset = latest.Assets.FirstOrDefault(candidate => string.Equals(
            candidate.Name,
            ChecksumFile.AssetName,
            StringComparison.OrdinalIgnoreCase));

        // Releases from before checksums were published can't be verified.
        // Once every supported release has the file this can become an error.
        if (checksumAsset is null)
        {
            log.Info($"Release {latest.Tag} has no {ChecksumFile.AssetName}, so {asset.Name} wasn't verified.");

            return;
        }

        var checksumPath = Path.Combine(downloadDirectory, ChecksumFile.AssetName);

        await downloader
            .DownloadAsync(checksumAsset.DownloadUrl, checksumPath, null, cancellationToken)
            .ConfigureAwait(false);

        var digests = ChecksumFile.Parse(await File.ReadAllTextAsync(checksumPath, cancellationToken)
            .ConfigureAwait(false));

        if (!digests.TryGetValue(asset.Name, out var expected))
        {
            throw new ChecksumMismatchException(
                $"{ChecksumFile.AssetName} in {latest.Tag} has no entry for {asset.Name}.");
        }

        var actual = ChecksumFile.ComputeSha256(archivePath);

        if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
        {
            throw new ChecksumMismatchException(
                $"{asset.Name} has SHA-256 {actual}, but {ChecksumFile.AssetName} says {expected}.");
        }

        log.Info($"Verified {asset.Name} against {ChecksumFile.AssetName}.");
    }
}
