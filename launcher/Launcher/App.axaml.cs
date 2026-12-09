using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Jukebox.Launcher.Autostart;
using Jukebox.Launcher.Logging;
using Jukebox.Launcher.Network;
using Jukebox.Launcher.Notifications;
using Jukebox.Launcher.Platform;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Settings;
using Jukebox.Launcher.SingleInstance;
using Jukebox.Launcher.Tray;
using Jukebox.Launcher.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace Jukebox.Launcher;

public partial class App : Application
{
    // Longer than the manager's grace period, so a server that ignores the
    // stop request still gets killed before the launcher gives up waiting.
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(15);

    private static IServiceProvider? configuredServices;

    private readonly List<IDisposable> subscriptions = new();
    private readonly List<PosixSignalRegistration> signalRegistrations = new();

    private LauncherActions? actions;
    private ILauncherLog log = NullLauncherLog.Instance;
    private ITrayIconHost? trayIcon;
    private TrayMenu? trayMenu;

    public App()
    {
        Services = configuredServices ?? Program.BuildServiceProvider();
    }

    public IServiceProvider Services { get; }

    public static void ConfigureServices(IServiceProvider services)
    {
        configuredServices = services;
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var desktop = ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;

        if (desktop is not null)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            log = Services.GetService<ILauncherLog>() ?? NullLauncherLog.Instance;
            actions = CreateActions(desktop);
        }

        CreateTrayIcon();

        if (desktop is not null)
        {
            var processManager = Services.GetService<IServerProcessManager>();

            log.Info($"Launcher {Services.GetRequiredService<IVersionProvider>().Current} started.");

            ListenForActivation();
            ListenForTerminationSignals(desktop);
            ListenForServerState(processManager);
            ListenForSettings();
            ListenForLauncherUpdates();
            StartNotifications(processManager);
            ApplyStartAtLogin(Services.GetService<ILauncherSettingsStore>()?.Current.StartAtLogin ?? true);
            StartServer(desktop, processManager);
            StartUpdateScheduler();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void ApplyPort(int port)
    {
        var manager = Services.GetService<ServerProcessManager>();

        if (manager is null || manager.Port == port)
        {
            return;
        }

        manager.Port = port;
        log.Info($"The port changed to {port}. Restarting the server.");
        _ = actions?.RestartServer();
    }

    // Enable runs on every launch even when it's already on, which repairs
    // the entry if the launcher was moved or updated to a new folder.
    private void ApplyStartAtLogin(bool enabled)
    {
        var autostart = Services.GetService<IAutostartService>();

        if (autostart is null)
        {
            return;
        }

        try
        {
            if (enabled)
            {
                autostart.Enable();
            }
            else if (autostart.IsEnabled())
            {
                autostart.Disable();
            }
        }
        catch (Exception error)
        {
            var action = enabled ? "turn on" : "turn off";

            log.Error(
                $"Couldn't {action} start at login: {error.Message}. "
                + "Try again from the tray menu, or change it in your system's startup apps settings.");
        }
    }

    private LauncherActions CreateActions(IClassicDesktopStyleApplicationLifetime desktop)
    {
        return new LauncherActions(
            desktop,
            Services.GetRequiredService<IVersionProvider>(),
            new LauncherActionsDependencies
            {
                LanAddresses = Services.GetService<ILanAddressProvider>(),
                Log = log,
                LogsDirectory = Services.GetService<LauncherDirectories>()?.Logs,
                Notifier = Services.GetService<INotifier>(),
                ProcessManager = Services.GetService<IServerProcessManager>(),
                Scheduler = Services.GetService<IUpdateScheduler>(),
                SelfUpdater = Services.GetService<ILauncherSelfUpdater>(),
                ServerInstallation = Services.GetService<IServerInstallation>(),
                Settings = Services.GetService<ILauncherSettingsStore>(),
                Shell = Services.GetService<IDesktopShell>(),
                StatusBus = Services.GetService<IUpdateStatusBus>(),
            });
    }

    private void CreateTrayIcon()
    {
        trayMenu = new TrayMenu(actions);
        trayMenu.SetStartAtLogin(Services.GetService<ILauncherSettingsStore>()?.Current.StartAtLogin ?? true);
        trayMenu.SetReadyLauncherVersion(Services.GetService<ILauncherSelfUpdater>()?.ReadyVersion);

        trayIcon = CreateWindowsTrayIcon(trayMenu)
            ?? new AvaloniaTrayIconHost(this, trayMenu, () => actions?.OpenJukebox());
    }

    // Only registered when the launcher runs for real on Windows, so tests
    // and other platforms use Avalonia's tray icon.
    private ITrayIconHost? CreateWindowsTrayIcon(TrayMenu menu)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var windowsTrayIcon = Services.GetService<WindowsTrayIcon>();

        if (windowsTrayIcon is null)
        {
            return null;
        }

        windowsTrayIcon.SetToolTip("Jukebox: Starting");

        try
        {
            windowsTrayIcon.Attach(menu, () => actions?.OpenJukebox(), () => actions?.ShowStatus());

            return windowsTrayIcon;
        }
        catch (Exception error)
        {
            windowsTrayIcon.Dispose();
            log.Error(
                $"Couldn't add the Windows tray icon: {error.Message}. "
                + "Jukebox is using a simpler tray icon instead. Restart Jukebox to try again.");

            return null;
        }
    }

    private void ListenForActivation()
    {
        var activationSource = Services.GetService<IInstanceActivationSource>();

        if (activationSource is null)
        {
            return;
        }

        activationSource.Activated += (_, _) => Dispatcher.UIThread.Post(() => actions?.ShowStatus());
    }

    private void ListenForLauncherUpdates()
    {
        var selfUpdater = Services.GetService<ILauncherSelfUpdater>();

        if (selfUpdater is null)
        {
            return;
        }

        selfUpdater.ReadyVersionChanged += (_, _) =>
        {
            var version = selfUpdater.ReadyVersion;

            Dispatcher.UIThread.Post(() => trayMenu?.SetReadyLauncherVersion(version));
        };
    }

    private void ListenForServerState(IServerProcessManager? processManager)
    {
        if (processManager is null)
        {
            return;
        }

        processManager.StateChanged += (_, eventArguments) =>
        {
            var state = eventArguments.State;
            var detail = eventArguments.Detail;

            Dispatcher.UIThread.Post(() => ShowServerState(state, detail));
        };

        ShowServerState(processManager.State, processManager.StateDetail);
    }

    private void ListenForSettings()
    {
        var settings = Services.GetService<ILauncherSettingsStore>();

        if (settings is null)
        {
            return;
        }

        settings.Changed += (_, eventArguments) => Dispatcher.UIThread.Post(() =>
        {
            var previous = eventArguments.Previous;
            var current = eventArguments.Current;

            if (previous.StartAtLogin != current.StartAtLogin)
            {
                ApplyStartAtLogin(current.StartAtLogin);
                trayMenu?.SetStartAtLogin(current.StartAtLogin);
            }

            if (previous.Port != current.Port)
            {
                ApplyPort(current.Port);
            }
        });
    }

    // Logging out on macOS and Linux sends SIGTERM. Turning it into a normal
    // shutdown lets the Exit handler stop the server instead of orphaning it.
    private void ListenForTerminationSignals(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (var signal in new[] { PosixSignal.SIGINT, PosixSignal.SIGTERM })
        {
            signalRegistrations.Add(PosixSignalRegistration.Create(signal, context =>
            {
                context.Cancel = true;
                Dispatcher.UIThread.Post(() => desktop.Shutdown());
            }));
        }
    }

    private void ShowServerState(ServerProcessState state, string detail)
    {
        var port = Services.GetService<ILauncherSettingsStore>()?.Current.Port ?? LauncherSettings.Default.Port;
        var status = TrayStatus.From(state, detail, port);

        trayMenu?.Update(status);

        if (trayIcon is null)
        {
            return;
        }

        trayIcon.SetIcon(status.Icon);
        trayIcon.SetToolTip(Truncate(status.Tooltip));
    }

    private void StartNotifications(IServerProcessManager? processManager)
    {
        var notifier = Services.GetService<INotifier>();

        if (notifier is not null)
        {
            subscriptions.Add(new LauncherNotifications(
                notifier,
                processManager,
                Services.GetService<IUpdateScheduler>()));
        }

        var settings = Services.GetService<ILauncherSettingsStore>();
        var shell = Services.GetService<IDesktopShell>();

        if (processManager is not null && settings is not null && shell is not null)
        {
            subscriptions.Add(new FirstRunWelcome(processManager, settings, shell, log));
        }
    }

    private void StartServer(
        IClassicDesktopStyleApplicationLifetime desktop,
        IServerProcessManager? processManager)
    {
        var manager = Services.GetService<ServerProcessManager>();
        var settings = Services.GetService<ILauncherSettingsStore>();

        if (manager is not null && settings is not null)
        {
            manager.Port = settings.Current.Port;
        }

        // Exit, not ShutdownRequested: Shutdown() from the Quit item skips
        // ShutdownRequested, which used to leave the server running.
        desktop.Exit += (_, _) => StopEverything(processManager);

        if (processManager is null)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await processManager.StartAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                log.Error($"Could not start the server: {error.Message}");
            }
        });
    }

    private void StartUpdateScheduler()
    {
        var scheduler = Services.GetService<UpdateScheduler>();

        if (scheduler is null)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await scheduler.RunAsync().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                log.Error($"Automatic update checks stopped: {error.Message}. Restart Jukebox to turn them back on.");
            }
        });
    }

    private void StopEverything(IServerProcessManager? processManager)
    {
        Services.GetService<UpdateScheduler>()?.Dispose();

        foreach (var subscription in subscriptions)
        {
            subscription.Dispose();
        }

        foreach (var registration in signalRegistrations)
        {
            registration.Dispose();
        }

        if (processManager is not null)
        {
            try
            {
                if (!processManager.StopAsync(CancellationToken.None).Wait(ShutdownTimeout))
                {
                    log.Error(
                        $"The server didn't stop within {ShutdownTimeout.TotalSeconds} seconds "
                        + "while the launcher was quitting.");
                }
            }
            catch (Exception error)
            {
                log.Error($"Could not stop the server cleanly: {error.Message}");
            }
        }

        // A downloaded launcher update installs once this process is gone.
        var selfUpdater = Services.GetService<ILauncherSelfUpdater>();

        if (selfUpdater?.ReadyVersion is not null)
        {
            selfUpdater.ApplyOnExit();
        }

        // Otherwise the icon lingers in the tray until the pointer moves over it.
        (trayIcon as IDisposable)?.Dispose();

        log.Info("Launcher exited.");
    }

    // Windows cuts tray tooltips off at 127 characters.
    private static string Truncate(string text) => text.Length <= 120 ? text : text[..119] + "…";
}
