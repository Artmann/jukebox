using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Logging;

namespace Jukebox.Launcher.Server;

public sealed class ServerProcessManager : IServerProcessManager, IServerProcessGate
{
    private static readonly TimeSpan CrashWindow = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan[] RestartDelays =
    {
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
    };

    private const string ExitOnStdinCloseVariable = "JUKEBOX_EXIT_ON_STDIN_CLOSE";
    private const int MaxCrashesInWindow = 5;

    private readonly Func<TimeSpan, CancellationToken, Task> delay;
    private readonly IServerExecutableLocator executableLocator;
    private readonly IServerInstallation installation;
    private readonly ILauncherLog log;
    private readonly Func<DateTimeOffset> nowProvider;
    private readonly SemaphoreSlim operationLock = new(1, 1);
    private readonly ServerProcessManagerOptions options;
    private readonly IServerProbe probe;
    private readonly IProcessFactory processFactory;
    private readonly object stateLock = new();

    private IManagedProcess? currentProcess;
    private int activePort;
    private int port;
    private string stateDetail = string.Empty;
    private ServerProcessState state = ServerProcessState.Stopped;
    private CancellationTokenSource? supervisionCancellation;
    private Task supervisionTask = Task.CompletedTask;

    public ServerProcessManager(
        IServerInstallation installation,
        IServerExecutableLocator executableLocator,
        IProcessFactory processFactory,
        IServerProbe probe,
        ILauncherLog log)
        : this(
            installation,
            executableLocator,
            processFactory,
            probe,
            Task.Delay,
            () => DateTimeOffset.UtcNow,
            ServerProcessManagerOptions.Default,
            log)
    {
    }

    // The delay is only used for the restart backoff, so tests can record it
    // without slowing down. Health polling always waits in real time.
    public ServerProcessManager(
        IServerInstallation installation,
        IServerExecutableLocator executableLocator,
        IProcessFactory processFactory,
        IServerProbe probe,
        Func<TimeSpan, CancellationToken, Task> delay,
        Func<DateTimeOffset> nowProvider,
        ServerProcessManagerOptions options,
        ILauncherLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(installation);
        ArgumentNullException.ThrowIfNull(executableLocator);
        ArgumentNullException.ThrowIfNull(processFactory);
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(delay);
        ArgumentNullException.ThrowIfNull(nowProvider);
        ArgumentNullException.ThrowIfNull(options);

        this.installation = installation;
        this.executableLocator = executableLocator;
        this.processFactory = processFactory;
        this.probe = probe;
        this.delay = delay;
        this.nowProvider = nowProvider;
        this.options = options;
        this.log = log ?? NullLauncherLog.Instance;
        port = options.Port;
    }

    public event EventHandler<ServerProcessStateChangedEventArgs>? StateChanged;

    public string LogFilePath => Path.Combine(DataDirectory, "logs", "server.log");

    // Read on every start, so a new port takes effect on the next restart.
    public int Port
    {
        get
        {
            lock (stateLock)
            {
                return port;
            }
        }

        set
        {
            lock (stateLock)
            {
                port = value;
            }
        }
    }

    public ServerProcessState State
    {
        get
        {
            lock (stateLock)
            {
                return state;
            }
        }
    }

    public string StateDetail
    {
        get
        {
            lock (stateLock)
            {
                return stateDetail;
            }
        }
    }

    private string DataDirectory =>
        Path.GetDirectoryName(installation.InstallDirectory)
            ?? throw new InvalidOperationException(
                $"Install directory has no parent: {installation.InstallDirectory}.");

    private string PidFilePath => Path.Combine(DataDirectory, "server.pid");

    public async Task RestartAsync(CancellationToken cancellationToken)
    {
        await StopAsync(cancellationToken).ConfigureAwait(false);
        await StartAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task StartAfterUpdateAsync(CancellationToken cancellationToken) =>
        StartAsync(cancellationToken);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (State is ServerProcessState.Starting
                or ServerProcessState.Running
                or ServerProcessState.Restarting)
            {
                return;
            }

            var executablePath = executableLocator.Locate();

            if (executablePath is null)
            {
                if (installation.GetInstalled() is null)
                {
                    SetState(ServerProcessState.NotInstalled, "Server not installed yet.");
                }
                else
                {
                    SetState(
                        ServerProcessState.Failed,
                        $"Server executable not found in {installation.InstallDirectory}. "
                        + "Choose Check for updates in the tray menu to reinstall it.");
                }

                return;
            }

            KillOrphanFromPreviousLaunch();

            // Pinned for this run, so a port changed in Settings while the
            // server runs doesn't send health checks to the wrong place.
            activePort = Port;

            if (await probe.IsPortInUseAsync(activePort, cancellationToken).ConfigureAwait(false))
            {
                SetState(ServerProcessState.Failed, PortInUseMessage());

                return;
            }

            SetState(ServerProcessState.Starting, "Server starting…");

            IManagedProcess process;

            try
            {
                process = processFactory.Start(BuildStartInfo(executablePath));
            }
            catch (Exception error)
            {
                SetState(
                    ServerProcessState.Failed,
                    $"Couldn't start the server: {error.Message}. "
                    + $"Check the log at {LogFilePath}.");

                return;
            }

            WritePidFile(process.Id);
            log.Info($"Server started with PID {process.Id}.");

            var cancellation = new CancellationTokenSource();

            lock (stateLock)
            {
                currentProcess = process;
                supervisionCancellation = cancellation;
            }

            supervisionTask = SuperviseAsync(process, executablePath, cancellation.Token);
        }
        finally
        {
            operationLock.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            IManagedProcess? process;
            CancellationTokenSource? cancellation;
            Task supervision;

            lock (stateLock)
            {
                process = currentProcess;
                cancellation = supervisionCancellation;
                supervision = supervisionTask;
                currentProcess = null;
                supervisionCancellation = null;
                supervisionTask = Task.CompletedTask;
            }

            if (process is null && cancellation is null)
            {
                return;
            }

            try
            {
                cancellation?.Cancel();

                if (process is not null)
                {
                    await TerminateAsync(process).ConfigureAwait(false);
                }

                await AwaitCompletionIgnoringCancellation(supervision).ConfigureAwait(false);

                // The loop can spawn a replacement between its last cancellation
                // check and Cancel() above — terminate that straggler too.
                IManagedProcess? straggler;

                lock (stateLock)
                {
                    straggler = currentProcess;
                    currentProcess = null;
                }

                if (straggler is not null)
                {
                    await TerminateAsync(straggler).ConfigureAwait(false);
                    straggler.Dispose();
                }
            }
            finally
            {
                cancellation?.Dispose();
                process?.Dispose();
                DeletePidFile();
                SetState(ServerProcessState.Stopped, "Server stopped");
                log.Info("Server stopped.");
            }
        }
        finally
        {
            operationLock.Release();
        }
    }

    public Task StopForUpdateAsync(CancellationToken cancellationToken) =>
        StopAsync(cancellationToken);

    private static async Task AwaitCompletionIgnoringCancellation(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static string DescribeDuration(TimeSpan duration)
    {
        if (duration >= TimeSpan.FromMinutes(1) && duration.TotalMinutes % 1 == 0)
        {
            var minutes = (int)duration.TotalMinutes;

            return minutes == 1 ? "1 minute" : $"{minutes} minutes";
        }

        if (duration >= TimeSpan.FromSeconds(1))
        {
            var seconds = (int)Math.Round(duration.TotalSeconds);

            return seconds == 1 ? "1 second" : $"{seconds} seconds";
        }

        return $"{(int)duration.TotalMilliseconds} milliseconds";
    }

    private ServerProcessStartInfo BuildStartInfo(string executablePath)
    {
        var workingDirectory = Path.GetDirectoryName(executablePath)
            ?? throw new InvalidOperationException(
                $"Server executable has no parent directory: {executablePath}.");
        var logPath = ServerLogFile.PrepareForStart(DataDirectory);

        return new ServerProcessStartInfo(executablePath, workingDirectory, logPath)
        {
            Environment = new Dictionary<string, string>
            {
                [ExitOnStdinCloseVariable] = "1",
                ["PORT"] = activePort.ToString(CultureInfo.InvariantCulture),
            },
        };
    }

    private void DeletePidFile()
    {
        try
        {
            if (File.Exists(PidFilePath))
            {
                File.Delete(PidFilePath);
            }
        }
        catch (IOException)
        {
        }
    }

    // Called when the server never answered. Kills it unless StopAsync has
    // already taken ownership of the process.
    private async Task FailUnresponsiveStartupAsync(IManagedProcess process)
    {
        bool owned;

        lock (stateLock)
        {
            owned = ReferenceEquals(currentProcess, process);

            if (owned)
            {
                currentProcess = null;
            }
        }

        if (!owned)
        {
            return;
        }

        process.Kill();

        using var killCancellation = new CancellationTokenSource(options.StopGracePeriod);

        try
        {
            await process.WaitForExitAsync(killCancellation.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (
            error is OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
        }

        process.Dispose();
        DeletePidFile();

        var message =
            $"The server started but didn't respond within {DescribeDuration(options.StartupTimeout)}. "
            + $"Check the log at {LogFilePath}, then choose Restart server from the tray menu.";

        log.Error(message);
        SetState(ServerProcessState.Failed, message);
    }

    private void KillOrphanFromPreviousLaunch()
    {
        if (!File.Exists(PidFilePath))
        {
            return;
        }

        var content = File.ReadAllText(PidFilePath).Trim();

        if (int.TryParse(content, NumberStyles.Integer, CultureInfo.InvariantCulture, out var processId))
        {
            var executablePath = processFactory.GetExecutablePath(processId);

            if (executablePath is not null)
            {
                var installRoot = Path.TrimEndingDirectorySeparator(
                    Path.GetFullPath(installation.InstallDirectory));
                var fullExecutablePath = Path.GetFullPath(executablePath);

                if (fullExecutablePath.StartsWith(
                        installRoot + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                {
                    log.Info($"Stopping server left over from a previous launch (PID {processId}).");
                    processFactory.KillById(processId);
                }
            }
        }

        DeletePidFile();
    }

    private string PortInUseMessage() =>
        $"Jukebox couldn't start because port {activePort} is already in use by another program. "
        + "Close that program or pick another port in Settings, then choose Restart server from the tray menu.";

    private void SetState(ServerProcessState newState, string detail)
    {
        lock (stateLock)
        {
            state = newState;
            stateDetail = detail;
        }

        StateChanged?.Invoke(this, new ServerProcessStateChangedEventArgs(newState, detail));
    }

    private async Task SuperviseAsync(
        IManagedProcess process,
        string executablePath,
        CancellationToken cancellationToken)
    {
        var crashTimes = new List<DateTimeOffset>();
        var current = process;

        while (true)
        {
            var exitTask = current.WaitForExitAsync(cancellationToken);
            var outcome = await WaitForStartupAsync(exitTask, cancellationToken).ConfigureAwait(false);

            if (outcome == StartupOutcome.Cancelled)
            {
                return;
            }

            if (outcome == StartupOutcome.TimedOut)
            {
                await FailUnresponsiveStartupAsync(current).ConfigureAwait(false);

                return;
            }

            if (outcome == StartupOutcome.Healthy)
            {
                SetState(ServerProcessState.Running, "Server running");
                log.Info($"Server is responding on port {activePort}.");
            }

            int exitCode;

            try
            {
                exitCode = await exitTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            current.Dispose();

            lock (stateLock)
            {
                currentProcess = null;
            }

            log.Error($"Server exited unexpectedly with code {exitCode}.");

            var now = nowProvider();

            crashTimes.Add(now);
            crashTimes.RemoveAll(crashTime => now - crashTime > CrashWindow);

            if (crashTimes.Count >= MaxCrashesInWindow)
            {
                var message =
                    "The server keeps crashing and has been stopped. "
                    + $"Check the log at {LogFilePath}, "
                    + "then choose Restart server from the tray menu to try again.";

                DeletePidFile();
                log.Error(message);
                SetState(ServerProcessState.Failed, message);

                return;
            }

            var delayIndex = Math.Min(crashTimes.Count - 1, RestartDelays.Length - 1);

            SetState(
                ServerProcessState.Restarting,
                $"Server exited unexpectedly (code {exitCode}). Restarting…");

            try
            {
                await delay(RestartDelays[delayIndex], cancellationToken).ConfigureAwait(false);

                if (await probe.IsPortInUseAsync(activePort, cancellationToken).ConfigureAwait(false))
                {
                    DeletePidFile();
                    log.Error(PortInUseMessage());
                    SetState(ServerProcessState.Failed, PortInUseMessage());

                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                current = processFactory.Start(BuildStartInfo(executablePath));
            }
            catch (Exception error)
            {
                var message =
                    $"Couldn't start the server: {error.Message}. "
                    + $"Check the log at {LogFilePath}.";

                DeletePidFile();
                log.Error(message);
                SetState(ServerProcessState.Failed, message);

                return;
            }

            lock (stateLock)
            {
                currentProcess = current;
            }

            WritePidFile(current.Id);
            log.Info($"Server restarted with PID {current.Id}.");
        }
    }

    private async Task TerminateAsync(IManagedProcess process)
    {
        if (process.RequestGracefulExit())
        {
            using var graceCancellation = new CancellationTokenSource(options.StopGracePeriod);

            try
            {
                await process.WaitForExitAsync(graceCancellation.Token).ConfigureAwait(false);

                return;
            }
            catch (Exception error) when (
                error is OperationCanceledException or ObjectDisposedException or InvalidOperationException)
            {
            }

            log.Error(
                $"The server didn't exit within {DescribeDuration(options.StopGracePeriod)} "
                + "of being asked to, so it was killed.");
        }

        process.Kill();

        using var killCancellation = new CancellationTokenSource(options.StopGracePeriod);

        try
        {
            await process.WaitForExitAsync(killCancellation.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (
            error is OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    // Polls the server until it answers, exits, or runs out of time. The exit
    // task is shared with the caller so an early crash is seen immediately.
    private async Task<StartupOutcome> WaitForStartupAsync(
        Task<int> exitTask,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        while (true)
        {
            if (exitTask.IsCompleted)
            {
                return exitTask.IsCompletedSuccessfully ? StartupOutcome.Exited : StartupOutcome.Cancelled;
            }

            try
            {
                if (await probe.RespondsAsync(activePort, cancellationToken).ConfigureAwait(false))
                {
                    return cancellationToken.IsCancellationRequested
                        ? StartupOutcome.Cancelled
                        : StartupOutcome.Healthy;
                }

                if (stopwatch.Elapsed >= options.StartupTimeout)
                {
                    return StartupOutcome.TimedOut;
                }

                var pollDelay = Task.Delay(options.HealthPollInterval, cancellationToken);

                await Task.WhenAny(exitTask, pollDelay).ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException)
            {
                return StartupOutcome.Cancelled;
            }
        }
    }

    private void WritePidFile(int processId)
    {
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(
            PidFilePath,
            processId.ToString(CultureInfo.InvariantCulture));
    }

    private enum StartupOutcome
    {
        Cancelled,
        Exited,
        Healthy,
        TimedOut,
    }
}
