using System;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Logging;

namespace Jukebox.Launcher.Updates;

// Downloads launcher updates in the background and installs them when the
// launcher quits, so an update never interrupts the server mid-session.
public sealed class LauncherSelfUpdater : ILauncherSelfUpdater
{
    private readonly SemaphoreSlim checkLock = new(1, 1);
    private readonly ILauncherLog log;
    private readonly ILauncherPackageManager packages;

    private bool reportedNotInstalled;
    private bool restartAfterExit;

    public LauncherSelfUpdater(ILauncherPackageManager packages, ILauncherLog log)
    {
        ArgumentNullException.ThrowIfNull(packages);
        ArgumentNullException.ThrowIfNull(log);

        this.packages = packages;
        this.log = log;
    }

    public event EventHandler? ReadyVersionChanged;

    public string? ReadyVersion { get; private set; }

    public void ApplyOnExit()
    {
        var version = ReadyVersion;

        if (version is null)
        {
            return;
        }

        try
        {
            packages.ApplyAfterExit(restartAfterExit);
            log.Info($"Installing launcher {version} now that Jukebox has quit.");
        }
        catch (Exception error)
        {
            log.Error(
                $"Jukebox couldn't install launcher {version}: {Describe(error)}. "
                + "It will download the update again the next time it starts.");
        }
    }

    public async Task CheckAsync(bool downloadUpdates, CancellationToken cancellationToken)
    {
        if (!packages.IsInstalled)
        {
            ReportNotInstalled();

            return;
        }

        // One update waiting for a restart is enough, and two checks at once
        // would download the same package twice.
        if (ReadyVersion is not null || !await checkLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        string? version = null;

        try
        {
            version = await packages.FindUpdateAsync(cancellationToken).ConfigureAwait(false);

            if (version is null)
            {
                return;
            }

            if (!downloadUpdates)
            {
                log.Info(
                    $"Launcher {version} is available. Choose Check for updates in the tray menu to download it.");

                return;
            }

            await packages.DownloadAsync(cancellationToken).ConfigureAwait(false);

            ReadyVersion = version;
            log.Info($"Launcher {version} is downloaded and installs the next time Jukebox restarts.");
            ReadyVersionChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            log.Error(version is null
                ? $"Jukebox couldn't check for launcher updates: {Describe(error)}. It will try again later."
                : $"Jukebox couldn't update itself to {version}: {Describe(error)}. "
                    + "It will keep running the current version and try again later.");
        }
        finally
        {
            checkLock.Release();
        }
    }

    public void RestartAfterExit() => restartAfterExit = true;

    // Exception messages usually end with a period, and these messages add
    // their own sentence after it.
    private static string Describe(Exception error) => error.Message.TrimEnd('.');

    private void ReportNotInstalled()
    {
        if (reportedNotInstalled)
        {
            return;
        }

        reportedNotInstalled = true;
        log.Info(
            "This launcher wasn't installed with the Jukebox installer, so it can't update itself. "
            + "Install it from the latest GitHub release to get automatic updates.");
    }
}
