using System;
using System.IO;
using System.Net.Http;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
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
using Velopack;

namespace Jukebox.Launcher;

internal static class Program
{
    [STAThread]
    public static void Main(string[] arguments)
    {
        // Velopack runs the launcher with special arguments while it installs,
        // updates or uninstalls it. Run handles those and exits before the tray
        // app starts, so it has to come first.
        var velopack = VelopackApp.Build();

        // Only the Windows installer has an uninstaller. On macOS and Linux the
        // app is deleted by hand, and the stale login entry does nothing.
        if (OperatingSystem.IsWindows())
        {
            velopack.OnBeforeUninstallFastCallback(_ => RemoveAutostart());
        }

        velopack.Run();

        var dataDirectory = LauncherPaths.DataDirectory();
        var log = new FileLauncherLog(LauncherPaths.LauncherLogPath(dataDirectory));
        var pipeName = InstanceActivationChannel.DefaultPipeName();

        using var instanceLock = TryAcquireInstanceLock(dataDirectory, log, out var lockFailed);

        // Autostart and a manual launch can race at login. The second one
        // hands off to the first and exits, so only one launcher supervises
        // the server.
        if (instanceLock is null && !lockFailed)
        {
            InstanceActivationChannel.TrySignalRunningInstance(pipeName, TimeSpan.FromSeconds(1));
            log.Info("Jukebox is already running. Look for its icon in the system tray.");

            return;
        }

        using var activationChannel = new InstanceActivationChannel(pipeName, log);

        activationChannel.Start();

        var services = new ServiceCollection();

        ConfigureServices(services, dataDirectory, log);
        services.AddSingleton<IInstanceActivationSource>(activationChannel);

        using var serviceProvider = services.BuildServiceProvider();

        App.ConfigureServices(serviceProvider);

        try
        {
            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(arguments, ShutdownMode.OnExplicitShutdown);
        }
        catch (Exception error)
        {
            log.Error($"The launcher crashed: {error}");

            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    public static IServiceProvider BuildServiceProvider()
    {
        var services = new ServiceCollection();
        var dataDirectory = LauncherPaths.DataDirectory();

        ConfigureServices(
            services,
            dataDirectory,
            new FileLauncherLog(LauncherPaths.LauncherLogPath(dataDirectory)));

        return services.BuildServiceProvider();
    }

    public static void ConfigureServices(
        IServiceCollection services,
        string dataDirectory,
        ILauncherLog log)
    {
        services.AddSingleton(log);
        services.AddSingleton(new LauncherDirectories(dataDirectory));
        services.AddSingleton<ILauncherSettingsStore>(_ =>
            new JsonLauncherSettingsStore(LauncherPaths.SettingsPath(dataDirectory), log));
        services.AddSingleton<IDesktopShell>(_ => new SystemDesktopShell(log));
        services.AddSingleton<ILanAddressProvider, SystemLanAddressProvider>();
        AddTrayServices(services, log);
        services.AddSingleton<IServerProbe, HttpServerProbe>();
        services.AddSingleton<IVersionProvider, AssemblyVersionProvider>();
        services.AddSingleton<IAutostartService>(_ => AutostartServiceFactory.Create());
        services.AddSingleton<HttpClient>(serviceProvider => CreateHttpClient(serviceProvider));
        services.AddSingleton<IGitHubReleaseClient>(serviceProvider =>
            new GitHubReleaseClient(serviceProvider.GetRequiredService<HttpClient>()));
        services.AddSingleton<IPlatformAssetSelector>(_ => new PlatformAssetSelector());
        services.AddSingleton<IServerInstallation>(_ => ServerInstallationFactory.Create(dataDirectory, log));
        services.AddSingleton<IServerExecutableLocator>(serviceProvider =>
            new ServerExecutableLocator(serviceProvider.GetRequiredService<IServerInstallation>()));
        services.AddSingleton<IProcessFactory>(_ => new SystemProcessFactory(log));
        services.AddSingleton<ServerProcessManager>(serviceProvider => new ServerProcessManager(
            serviceProvider.GetRequiredService<IServerInstallation>(),
            serviceProvider.GetRequiredService<IServerExecutableLocator>(),
            serviceProvider.GetRequiredService<IProcessFactory>(),
            serviceProvider.GetRequiredService<IServerProbe>(),
            log));
        services.AddSingleton<IServerProcessManager>(serviceProvider =>
            serviceProvider.GetRequiredService<ServerProcessManager>());
        services.AddSingleton<IServerProcessGate>(serviceProvider =>
            serviceProvider.GetRequiredService<ServerProcessManager>());
        services.AddSingleton<IUpdateStatusBus, UpdateStatusBus>();
        services.AddSingleton<IArchiveDownloader>(serviceProvider =>
            new HttpArchiveDownloader(CreateDownloadHttpClient(serviceProvider)));
        services.AddSingleton<IUpdateStateStore>(_ =>
            new JsonUpdateStateStore(LauncherPaths.UpdateStatePath(dataDirectory), log));
        services.AddSingleton<IPlaybackActivityProbe>(serviceProvider =>
        {
            var settings = serviceProvider.GetRequiredService<ILauncherSettingsStore>();

            return new HttpPlaybackActivityProbe(() => settings.Current.Port);
        });
        services.AddSingleton<IPlaybackIdleGate>(serviceProvider =>
            new PlaybackIdleGate(serviceProvider.GetRequiredService<IPlaybackActivityProbe>()));
        services.AddSingleton<IServerUpdater>(serviceProvider => new ServerUpdater(
            serviceProvider.GetRequiredService<IGitHubReleaseClient>(),
            serviceProvider.GetRequiredService<IPlatformAssetSelector>(),
            serviceProvider.GetRequiredService<IServerInstallation>(),
            serviceProvider.GetRequiredService<IArchiveDownloader>(),
            serviceProvider.GetRequiredService<IUpdateStatusBus>(),
            () => DateTimeOffset.UtcNow,
            new ServerUpdaterCollaborators
            {
                ExecutableLocator = serviceProvider.GetRequiredService<IServerExecutableLocator>(),
                IdleGate = serviceProvider.GetRequiredService<IPlaybackIdleGate>(),
                Log = log,
                ProcessGate = serviceProvider.GetRequiredService<IServerProcessGate>(),
                StateStore = serviceProvider.GetRequiredService<IUpdateStateStore>(),
            }));
        services.AddSingleton<ILauncherPackageManager>(_ =>
            new VelopackPackageManager(VelopackPackageManager.ChannelForCurrentPlatform(), log));
        services.AddSingleton<ILauncherSelfUpdater>(serviceProvider =>
            new LauncherSelfUpdater(serviceProvider.GetRequiredService<ILauncherPackageManager>(), log));
        services.AddSingleton<UpdateScheduler>(serviceProvider => new UpdateScheduler(
            serviceProvider.GetRequiredService<IServerUpdater>(),
            serviceProvider.GetRequiredService<ILauncherSettingsStore>(),
            serviceProvider.GetRequiredService<IServerProcessManager>(),
            serviceProvider.GetService<ILauncherSelfUpdater>(),
            log));
        services.AddSingleton<IUpdateScheduler>(serviceProvider =>
            serviceProvider.GetRequiredService<UpdateScheduler>());
    }

    // Windows notifications go through the tray icon, so both are one object.
    // Elsewhere a small window in the corner of the screen does the job.
    private static void AddTrayServices(IServiceCollection services, ILauncherLog log)
    {
        if (!OperatingSystem.IsWindows())
        {
            services.AddSingleton<INotifier, ToastNotifier>();

            return;
        }

        AddWindowsTrayServices(services, log);
    }

    [SupportedOSPlatform("windows")]
    private static void AddWindowsTrayServices(IServiceCollection services, ILauncherLog log)
    {
        services.AddSingleton(_ => new WindowsTrayIcon(new ToastNotifier(), log));
        services.AddSingleton<INotifier>(serviceProvider => serviceProvider.GetRequiredService<WindowsTrayIcon>());
    }

    // Uninstalling removes the launcher, so a login entry would point at a
    // missing file. Failing here must not block the uninstall.
    private static void RemoveAutostart()
    {
        try
        {
            var autostart = AutostartServiceFactory.Create();

            if (autostart.IsEnabled())
            {
                autostart.Disable();
            }
        }
        catch (Exception error)
        {
            var log = new FileLauncherLog(LauncherPaths.LauncherLogPath(LauncherPaths.DataDirectory()));

            log.Error(
                $"Couldn't remove Jukebox from the startup apps while uninstalling: {error.Message}. "
                + "Remove it in your system's startup apps settings.");
        }
    }

    // Returns null with lockFailed false when another launcher holds the lock.
    // If the lock can't be taken at all (a read-only data directory, say), the
    // launcher runs anyway rather than refusing to start.
    private static SingleInstanceLock? TryAcquireInstanceLock(
        string dataDirectory,
        ILauncherLog log,
        out bool lockFailed)
    {
        try
        {
            lockFailed = false;

            return SingleInstanceLock.TryAcquire(LauncherPaths.LockFilePath(dataDirectory));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.Error(
                $"Couldn't create the lock file in {dataDirectory}: {error.Message}. "
                + "Starting anyway, so make sure Jukebox isn't already open in the tray.");
            lockFailed = true;

            return null;
        }
    }

    private static HttpClient CreateHttpClient(IServiceProvider serviceProvider)
    {
        var version = serviceProvider.GetRequiredService<IVersionProvider>().Current;
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30),
        };

        client.DefaultRequestHeaders.UserAgent.ParseAdd($"JukeboxLauncher/{version}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

        return client;
    }

    private static HttpClient CreateDownloadHttpClient(IServiceProvider serviceProvider)
    {
        var version = serviceProvider.GetRequiredService<IVersionProvider>().Current;
        var client = new HttpClient
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan,
        };

        client.DefaultRequestHeaders.UserAgent.ParseAdd($"JukeboxLauncher/{version}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

        return client;
    }
}
