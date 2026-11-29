using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;
using Jukebox.Launcher.Logging;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Updates;
using Jukebox.Launcher.ViewModels;
using Jukebox.Launcher.Views;

namespace Jukebox.Launcher;

public sealed class LauncherActions
{
    private readonly IClassicDesktopStyleApplicationLifetime lifetime;
    private readonly ILauncherLog log;
    private readonly IServerProcessManager? processManager;
    private readonly IServerInstallation? serverInstallation;
    private readonly IUpdateStatusBus? statusBus;
    private readonly IVersionProvider versionProvider;

    private AboutWindow? aboutWindow;

    public LauncherActions(
        IClassicDesktopStyleApplicationLifetime lifetime,
        IVersionProvider versionProvider)
        : this(lifetime, versionProvider, null, null)
    {
    }

    public LauncherActions(
        IClassicDesktopStyleApplicationLifetime lifetime,
        IVersionProvider versionProvider,
        IServerInstallation? serverInstallation,
        IUpdateStatusBus? statusBus,
        IServerProcessManager? processManager = null,
        ILauncherLog? log = null)
    {
        this.lifetime = lifetime;
        this.versionProvider = versionProvider;
        this.serverInstallation = serverInstallation;
        this.statusBus = statusBus;
        this.processManager = processManager;
        this.log = log ?? NullLauncherLog.Instance;
    }

    public void Quit() => lifetime.Shutdown();

    // Runs in the background so the tray menu stays responsive while the
    // server shuts down. Progress shows up through the state events.
    public Task RestartServer()
    {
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
                log.Error($"Restarting the server failed: {error.Message}");
            }
        });
    }

    // A second click, or a second launch, brings the open window forward
    // instead of stacking another copy on top of it.
    public AboutWindow ShowAbout()
    {
        if (aboutWindow is not null)
        {
            aboutWindow.Activate();

            return aboutWindow;
        }

        var installedServer = serverInstallation?.GetInstalled();
        var latestServer = statusBus?.LatestServer;

        var window = new AboutWindow
        {
            DataContext = new AboutViewModel(
                versionProvider.Current,
                null,
                installedServer,
                latestServer,
                statusBus,
                processManager),
        };

        window.Closed += (_, _) =>
        {
            (window.DataContext as IDisposable)?.Dispose();

            if (ReferenceEquals(aboutWindow, window))
            {
                aboutWindow = null;
            }
        };

        aboutWindow = window;
        window.Show();

        return window;
    }
}
