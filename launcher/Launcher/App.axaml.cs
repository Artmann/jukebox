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
using Jukebox.Launcher.Server;
using Jukebox.Launcher.SingleInstance;
using Jukebox.Launcher.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace Jukebox.Launcher;

public partial class App : Application
{
    // Longer than the manager's grace period, so a server that ignores the
    // stop request still gets killed before the launcher gives up waiting.
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(15);

    private static IServiceProvider? configuredServices;

    private readonly List<PosixSignalRegistration> signalRegistrations = new();

    private LauncherActions? actions;
    private ILauncherLog log = NullLauncherLog.Instance;
    private CancellationTokenSource? updateCheckCancellation;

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
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            log = Services.GetService<ILauncherLog>() ?? NullLauncherLog.Instance;

            var versionProvider = Services.GetRequiredService<IVersionProvider>();
            var serverInstallation = Services.GetService<IServerInstallation>();
            var statusBus = Services.GetService<IUpdateStatusBus>();
            var processManager = Services.GetService<IServerProcessManager>();

            actions = new LauncherActions(
                desktop,
                versionProvider,
                serverInstallation,
                statusBus,
                processManager,
                log);

            updateCheckCancellation = new CancellationTokenSource();

            log.Info($"Launcher {versionProvider.Current} started.");

            ListenForActivation();
            ListenForTerminationSignals(desktop);
            TryEnableAutostart();
            StartServer(desktop, processManager);
            StartBackgroundUpdateCheck();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void ListenForActivation()
    {
        var activationSource = Services.GetService<IInstanceActivationSource>();

        if (activationSource is null)
        {
            return;
        }

        activationSource.Activated += (_, _) => Dispatcher.UIThread.Post(() => actions?.ShowAbout());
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

    private void OnAboutClicked(object? sender, EventArgs eventArguments) => actions?.ShowAbout();

    private void OnQuitClicked(object? sender, EventArgs eventArguments) => actions?.Quit();

    private void OnRestartServerClicked(object? sender, EventArgs eventArguments) =>
        _ = actions?.RestartServer();

    private void StartBackgroundUpdateCheck()
    {
        var updater = Services.GetService<IServerUpdater>();

        if (updater is null)
        {
            return;
        }

        var token = updateCheckCancellation is null
            ? CancellationToken.None
            : updateCheckCancellation.Token;

        _ = Task.Run(
            async () =>
            {
                try
                {
                    await updater.UpdateIfNewerAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception error)
                {
                    log.Error($"Background update check failed: {error.Message}");
                }
            },
            token);
    }

    private void StartServer(
        IClassicDesktopStyleApplicationLifetime desktop,
        IServerProcessManager? processManager)
    {
        // Exit, not ShutdownRequested: Shutdown() from the Quit item skips
        // ShutdownRequested, which used to leave the server running.
        desktop.Exit += (_, _) =>
        {
            updateCheckCancellation?.Cancel();

            foreach (var registration in signalRegistrations)
            {
                registration.Dispose();
            }

            if (processManager is null)
            {
                return;
            }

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

            log.Info("Launcher exited.");
        };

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

    private void TryEnableAutostart()
    {
        try
        {
            Services.GetRequiredService<IAutostartService>().Enable();
        }
        catch (Exception error)
        {
            log.Error(
                $"Couldn't turn on start at login: {error.Message}. "
                + "Jukebox still runs now, but you'll need to open it yourself after restarting.");
        }
    }
}
