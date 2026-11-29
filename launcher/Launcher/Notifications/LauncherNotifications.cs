using System;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Updates;

namespace Jukebox.Launcher.Notifications;

// Decides which events are worth interrupting the user for: a finished
// install or update, a rollback, and a server that stopped working.
public sealed class LauncherNotifications : IDisposable
{
    private readonly INotifier notifier;
    private readonly IServerProcessManager? processManager;
    private readonly IUpdateScheduler? scheduler;

    private ServerProcessState? lastState;

    public LauncherNotifications(
        INotifier notifier,
        IServerProcessManager? processManager,
        IUpdateScheduler? scheduler)
    {
        ArgumentNullException.ThrowIfNull(notifier);

        this.notifier = notifier;
        this.processManager = processManager;
        this.scheduler = scheduler;

        if (processManager is not null)
        {
            lastState = processManager.State;
            processManager.StateChanged += OnStateChanged;
        }

        if (scheduler is not null)
        {
            scheduler.UpdateFinished += OnUpdateFinished;
        }
    }

    public void Dispose()
    {
        if (processManager is not null)
        {
            processManager.StateChanged -= OnStateChanged;
        }

        if (scheduler is not null)
        {
            scheduler.UpdateFinished -= OnUpdateFinished;
        }
    }

    private void OnStateChanged(object? sender, ServerProcessStateChangedEventArgs eventArguments)
    {
        var previous = lastState;

        lastState = eventArguments.State;

        if (eventArguments.State == ServerProcessState.Failed && previous != ServerProcessState.Failed)
        {
            notifier.Show("Jukebox stopped working", eventArguments.Detail);
        }
    }

    private void OnUpdateFinished(object? sender, ServerUpdateFinishedEventArgs eventArguments)
    {
        var result = eventArguments.Result;

        switch (result.Outcome)
        {
            case ServerUpdateOutcome.Failed:
                notifier.Show("Jukebox couldn't update", result.Message ?? string.Empty);
                break;
            case ServerUpdateOutcome.RolledBack:
                notifier.Show("Jukebox went back to the previous version", result.Message ?? string.Empty);
                break;
            case ServerUpdateOutcome.Updated when result.PreviousVersion is null:
                notifier.Show("Jukebox is installed", $"Server {result.Version} is installed and starting.");
                break;
            case ServerUpdateOutcome.Updated:
                notifier.Show(
                    "Jukebox updated",
                    $"The server was updated from {result.PreviousVersion} to {result.Version}.");
                break;
        }
    }
}
