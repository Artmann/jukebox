using System;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Logging;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Settings;

namespace Jukebox.Launcher.Updates;

// Checks for server and launcher updates at launch, every six hours after
// that, and whenever the user asks. Watches each server update for a few
// minutes and rolls it back if the new version won't stay up.
public sealed class UpdateScheduler : IUpdateScheduler, IDisposable
{
    private readonly CancellationTokenSource cancellation = new();
    private readonly object checkLock = new();
    private readonly Func<TimeSpan, CancellationToken, Task> delay;
    private readonly ILauncherLog log;
    private readonly UpdateSchedulerOptions options;
    private readonly IServerProcessManager? processManager;
    private readonly ILauncherSelfUpdater? selfUpdater;
    private readonly ILauncherSettingsStore settings;
    private readonly IServerUpdater updater;

    private Task<ServerUpdateResult?>? runningCheck;

    public UpdateScheduler(
        IServerUpdater updater,
        ILauncherSettingsStore settings,
        IServerProcessManager? processManager,
        ILauncherSelfUpdater? selfUpdater,
        ILauncherLog log)
        : this(updater, settings, processManager, selfUpdater, log, Task.Delay, UpdateSchedulerOptions.Default)
    {
    }

    public UpdateScheduler(
        IServerUpdater updater,
        ILauncherSettingsStore settings,
        IServerProcessManager? processManager,
        ILauncherSelfUpdater? selfUpdater,
        ILauncherLog log,
        Func<TimeSpan, CancellationToken, Task> delay,
        UpdateSchedulerOptions options)
    {
        ArgumentNullException.ThrowIfNull(updater);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(delay);
        ArgumentNullException.ThrowIfNull(options);

        this.updater = updater;
        this.settings = settings;
        this.processManager = processManager;
        this.selfUpdater = selfUpdater;
        this.log = log;
        this.delay = delay;
        this.options = options;
    }

    // Raised after a server check or a rollback finishes, on a background
    // thread, so the app can tell the user what changed.
    public event EventHandler<ServerUpdateFinishedEventArgs>? UpdateFinished;

    // Completes when a rollback watch started by an update has finished.
    // Tests await it; the app doesn't need to.
    public Task RollbackWatch { get; private set; } = Task.CompletedTask;

    // Runs a check that always installs, whatever the automatic updates
    // setting says. A click while a check is running joins that check.
    public Task<ServerUpdateResult?> CheckNowAsync() => StartCheck(manual: true);

    public void Dispose()
    {
        cancellation.Cancel();
        cancellation.Dispose();
    }

    public Task RunAsync() => RunLoopAsync(cancellation.Token);

    private async Task<ServerUpdateResult?> CheckAsync(bool manual, CancellationToken cancellationToken)
    {
        var install = manual || settings.Current.AutomaticUpdates;
        ServerUpdateResult? result = null;

        try
        {
            result = await updater.UpdateIfNewerAsync(install, cancellationToken).ConfigureAwait(false);

            if (result.Outcome == ServerUpdateOutcome.Updated
                && result.PreviousVersion is not null
                && result.Version is not null)
            {
                RollbackWatch = WatchForFailedStartAsync(result.Version, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception error)
        {
            log.Error($"The server update check failed: {error}");
        }

        if (result is not null)
        {
            RaiseUpdateFinished(result);
        }

        if (selfUpdater is not null)
        {
            try
            {
                await selfUpdater.CheckAsync(install, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception error)
            {
                log.Error($"The launcher update check failed: {error}");
            }
        }

        return result;
    }

    private void RaiseUpdateFinished(ServerUpdateResult result)
    {
        try
        {
            UpdateFinished?.Invoke(this, new ServerUpdateFinishedEventArgs(result));
        }
        catch (Exception error)
        {
            log.Error($"Reporting the server update result failed: {error}");
        }
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await StartCheck(manual: false).ConfigureAwait(false);

            try
            {
                await delay(options.CheckInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private Task<ServerUpdateResult?> StartCheck(bool manual)
    {
        lock (checkLock)
        {
            if (runningCheck is { IsCompleted: false })
            {
                return runningCheck;
            }

            var token = cancellation.Token;

            runningCheck = Task.Run(() => CheckAsync(manual, token), CancellationToken.None);

            return runningCheck;
        }
    }

    private async Task WatchForFailedStartAsync(string version, CancellationToken cancellationToken)
    {
        if (processManager is null)
        {
            return;
        }

        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnStateChanged(object? sender, ServerProcessStateChangedEventArgs eventArguments)
        {
            if (eventArguments.State == ServerProcessState.Failed)
            {
                failed.TrySetResult();
            }
        }

        processManager.StateChanged += OnStateChanged;

        try
        {
            if (processManager.State == ServerProcessState.Failed)
            {
                failed.TrySetResult();
            }

            var window = delay(options.RollbackWindow, cancellationToken);
            var finished = await Task.WhenAny(failed.Task, window).ConfigureAwait(false);

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (finished != failed.Task)
            {
                log.Info($"Server {version} has stayed up since the update.");

                return;
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            processManager.StateChanged -= OnStateChanged;
        }

        log.Error($"Server {version} failed within {options.RollbackWindow.TotalMinutes} minutes of updating. Rolling back.");

        try
        {
            var result = await updater.RollBackAsync(version, cancellationToken).ConfigureAwait(false);

            RaiseUpdateFinished(result);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.Error($"Rolling back server {version} failed: {error}");
        }
    }
}
