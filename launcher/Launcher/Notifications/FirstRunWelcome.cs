using System;
using Jukebox.Launcher.Logging;
using Jukebox.Launcher.Network;
using Jukebox.Launcher.Platform;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Settings;

namespace Jukebox.Launcher.Notifications;

// Opens Jukebox in the browser the first time the server comes up, so a
// new user lands in the app instead of hunting for a tray icon.
public sealed class FirstRunWelcome : IDisposable
{
    private readonly object lockObject = new();
    private readonly ILauncherLog log;
    private readonly IServerProcessManager processManager;
    private readonly ILauncherSettingsStore settings;
    private readonly IDesktopShell shell;

    private bool subscribed;

    public FirstRunWelcome(
        IServerProcessManager processManager,
        ILauncherSettingsStore settings,
        IDesktopShell shell,
        ILauncherLog log)
    {
        ArgumentNullException.ThrowIfNull(processManager);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(log);

        this.processManager = processManager;
        this.settings = settings;
        this.shell = shell;
        this.log = log;

        if (settings.Current.HasOpenedBrowser)
        {
            return;
        }

        processManager.StateChanged += OnStateChanged;
        subscribed = true;

        if (processManager.State == ServerProcessState.Running)
        {
            Welcome();
        }
    }

    public void Dispose() => _ = Unsubscribe();

    private void OnStateChanged(object? sender, ServerProcessStateChangedEventArgs eventArguments)
    {
        if (eventArguments.State == ServerProcessState.Running)
        {
            Welcome();
        }
    }

    // Returns true for the one caller that actually unsubscribed, so two
    // Running events arriving together can't open the browser twice.
    private bool Unsubscribe()
    {
        lock (lockObject)
        {
            if (!subscribed)
            {
                return false;
            }

            processManager.StateChanged -= OnStateChanged;
            subscribed = false;

            return true;
        }
    }

    private void Welcome()
    {
        if (!Unsubscribe())
        {
            return;
        }

        shell.OpenUrl(ServerAddresses.Local(settings.Current.Port));

        try
        {
            settings.Save(settings.Current with { HasOpenedBrowser = true });
        }
        catch (Exception error)
        {
            log.Error(
                $"Couldn't remember that Jukebox opened in the browser: {error.Message}. "
                + "It may open again the next time Jukebox starts.");
        }
    }
}
