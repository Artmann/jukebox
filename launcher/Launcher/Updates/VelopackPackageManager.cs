using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Logging;
using Velopack;
using Velopack.Sources;

namespace Jukebox.Launcher.Updates;

public sealed class VelopackPackageManager : ILauncherPackageManager
{
    private static readonly string repositoryUrl = "https://github.com/Artmann/jukebox";

    private readonly UpdateManager? manager;

    private UpdateInfo? update;

    public VelopackPackageManager(string? channel, ILauncherLog log)
    {
        ArgumentNullException.ThrowIfNull(log);

        if (channel is null)
        {
            log.Info(
                $"There are no launcher updates for {RuntimeInformation.RuntimeIdentifier}. "
                + "Download new versions from the GitHub releases page.");

            return;
        }

        try
        {
            manager = new UpdateManager(
                new GithubSource(repositoryUrl, null, false),
                new UpdateOptions { ExplicitChannel = channel });
        }
        catch (Exception error)
        {
            log.Error($"Launcher updates are off because the updater couldn't start: {error.Message}");
        }
    }

    public bool IsInstalled => manager?.IsInstalled ?? false;

    // Must match velopack_channel in .github/workflows/release-launcher.yml.
    public static string? ChannelForCurrentPlatform()
    {
        var architecture = RuntimeInformation.OSArchitecture;

        if (OperatingSystem.IsWindows() && architecture == Architecture.X64)
        {
            return "win-x64";
        }

        if (OperatingSystem.IsMacOS() && architecture == Architecture.Arm64)
        {
            return "osx-arm64";
        }

        if (OperatingSystem.IsLinux() && architecture == Architecture.X64)
        {
            return "linux-x64";
        }

        return null;
    }

    public void ApplyAfterExit(bool restart)
    {
        var target = update?.TargetFullRelease
            ?? throw new InvalidOperationException("There is no downloaded launcher update to install.");

        RequireManager().WaitExitThenApplyUpdates(target, silent: true, restart: restart, Array.Empty<string>());
    }

    public Task DownloadAsync(CancellationToken cancellationToken)
    {
        var pending = update
            ?? throw new InvalidOperationException("Check for a launcher update before downloading it.");

        return RequireManager().DownloadUpdatesAsync(pending, null, cancellationToken);
    }

    public async Task<string?> FindUpdateAsync(CancellationToken cancellationToken)
    {
        update = await RequireManager().CheckForUpdatesAsync().ConfigureAwait(false);

        return update?.TargetFullRelease.Version.ToString();
    }

    private UpdateManager RequireManager() =>
        manager ?? throw new InvalidOperationException("Launcher updates aren't available for this installation.");
}
