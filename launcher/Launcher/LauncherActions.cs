using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;
using Jukebox.Launcher.Logging;
using Jukebox.Launcher.Network;
using Jukebox.Launcher.Notifications;
using Jukebox.Launcher.Platform;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Settings;
using Jukebox.Launcher.Updates;
using Jukebox.Launcher.ViewModels;
using Jukebox.Launcher.Views;

namespace Jukebox.Launcher;

// The launcher's optional collaborators. Leaving one out turns the actions
// that need it into no-ops, which keeps tests focused.
public sealed record LauncherActionsDependencies
{
    public static LauncherActionsDependencies None { get; } = new();

    public ILanAddressProvider? LanAddresses { get; init; }

    public ILauncherLog Log { get; init; } = NullLauncherLog.Instance;

    public string? LogsDirectory { get; init; }

    public INotifier? Notifier { get; init; }

    public IServerProcessManager? ProcessManager { get; init; }

    public IUpdateScheduler? Scheduler { get; init; }

    public ILauncherSelfUpdater? SelfUpdater { get; init; }

    public IServerInstallation? ServerInstallation { get; init; }

    public ILauncherSettingsStore? Settings { get; init; }

    public IDesktopShell? Shell { get; init; }

    public IUpdateStatusBus? StatusBus { get; init; }
}

public sealed class LauncherActions : ILauncherActions
{
    private readonly LauncherActionsDependencies dependencies;
    private readonly IClassicDesktopStyleApplicationLifetime lifetime;
    private readonly IVersionProvider versionProvider;

    private StatusWindow? statusWindow;

    public LauncherActions(
        IClassicDesktopStyleApplicationLifetime lifetime,
        IVersionProvider versionProvider)
        : this(lifetime, versionProvider, LauncherActionsDependencies.None)
    {
    }

    public LauncherActions(
        IClassicDesktopStyleApplicationLifetime lifetime,
        IVersionProvider versionProvider,
        LauncherActionsDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(lifetime);
        ArgumentNullException.ThrowIfNull(versionProvider);
        ArgumentNullException.ThrowIfNull(dependencies);

        this.lifetime = lifetime;
        this.versionProvider = versionProvider;
        this.dependencies = dependencies;
    }

    private int Port => dependencies.Settings?.Current.Port ?? LauncherSettings.Default.Port;

    public Task CheckForUpdates()
    {
        var scheduler = dependencies.Scheduler;

        if (scheduler is null)
        {
            return Task.CompletedTask;
        }

        // The status window shows the check's progress and result.
        ShowStatus();

        return Task.Run(async () =>
        {
            try
            {
                await scheduler.CheckNowAsync().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                dependencies.Log.Error($"Checking for updates failed: {error.Message}");
            }
        });
    }

    public bool CopyLanAddress()
    {
        var address = dependencies.LanAddresses?.FindAddress();

        if (address is null)
        {
            return false;
        }

        var url = ServerAddresses.Lan(address, Port);

        if (!CopyText(url))
        {
            return false;
        }

        dependencies.Notifier?.Show(
            "Address copied",
            $"Open {url} on a phone, TV or computer on the same network.");

        return true;
    }

    public bool CopyText(string text) => dependencies.Shell?.CopyText(text) ?? false;

    // Opening the browser on a server that isn't up only shows an error page,
    // so the status window, which says what's wrong, opens instead.
    public void OpenJukebox()
    {
        var state = dependencies.ProcessManager?.State;

        if (state is not null and not ServerProcessState.Running)
        {
            ShowStatus();

            return;
        }

        dependencies.Shell?.OpenUrl(ServerAddresses.Local(Port));
    }

    public void OpenLogsFolder()
    {
        if (dependencies.LogsDirectory is null)
        {
            return;
        }

        dependencies.Shell?.OpenFolder(dependencies.LogsDirectory);
    }

    public void Quit() => lifetime.Shutdown();

    // Runs in the background so the tray menu stays responsive while the
    // server shuts down. Progress shows up through the state events.
    public Task RestartServer()
    {
        var processManager = dependencies.ProcessManager;

        if (processManager is null)
        {
            return Task.CompletedTask;
        }

        return Task.Run(async () =>
        {
            try
            {
                await processManager.RestartAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                dependencies.Log.Error($"Restarting the server failed: {error.Message}");
            }
        });
    }

    // Quitting normally stops the server first. The update is applied once
    // the launcher has exited, and the new version starts after that.
    public void RestartToUpdate()
    {
        var selfUpdater = dependencies.SelfUpdater;

        if (selfUpdater?.ReadyVersion is null)
        {
            return;
        }

        selfUpdater.RestartAfterExit();
        Quit();
    }

    void ILauncherActions.ShowStatus() => ShowStatus();

    // A second click, or a second launch, brings the open window forward
    // instead of stacking another copy on top of it.
    public StatusWindow ShowStatus()
    {
        if (statusWindow is not null)
        {
            statusWindow.Activate();

            return statusWindow;
        }

        var window = new StatusWindow
        {
            DataContext = new StatusViewModel(
                versionProvider.Current,
                new StatusSources
                {
                    Actions = this,
                    LanAddresses = dependencies.LanAddresses,
                    ProcessManager = dependencies.ProcessManager,
                    SelfUpdater = dependencies.SelfUpdater,
                    ServerInstallation = dependencies.ServerInstallation,
                    Settings = dependencies.Settings,
                    StatusBus = dependencies.StatusBus,
                }),
        };

        window.Closed += (_, _) =>
        {
            (window.DataContext as IDisposable)?.Dispose();

            if (ReferenceEquals(statusWindow, window))
            {
                statusWindow = null;
            }
        };

        statusWindow = window;
        window.Show();

        return window;
    }

    public void ToggleStartAtLogin()
    {
        var settings = dependencies.Settings;

        if (settings is null)
        {
            return;
        }

        try
        {
            settings.Save(settings.Current with { StartAtLogin = !settings.Current.StartAtLogin });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            dependencies.Log.Error(
                $"Couldn't save the start at login setting: {error.Message}. "
                + "Check that you can write to the Jukebox folder, then try again.");
        }
    }
}
