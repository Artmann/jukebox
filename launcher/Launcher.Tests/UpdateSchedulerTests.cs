using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Settings;
using Jukebox.Launcher.Updates;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class UpdateSchedulerTests
{
    [Fact]
    public async Task ChecksAtLaunchAndThenEverySixHours()
    {
        var updater = new FakeUpdater();
        var delays = new DelayRecorder(stopAfter: 2);
        using var scheduler = new UpdateScheduler(
            updater,
            new MemorySettingsStore(LauncherSettings.Default),
            null,
            null,
            new RecordingLauncherLog(),
            delays.Delay,
            UpdateSchedulerOptions.Default);

        await scheduler.RunAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(new[] { true, true, true }, updater.InstallRequests);
        Assert.Equal(new[] { TimeSpan.FromHours(6), TimeSpan.FromHours(6), TimeSpan.FromHours(6) }, delays.Requested);
    }

    [Fact]
    public async Task OnlyReportsUpdatesWhenAutomaticUpdatesAreOff()
    {
        var updater = new FakeUpdater();
        using var scheduler = BuildScheduler(updater, LauncherSettings.Default with { AutomaticUpdates = false });

        await scheduler.CheckNowAsync();

        Assert.Equal(new[] { true }, updater.InstallRequests);

        var delays = new DelayRecorder(stopAfter: 0);
        using var automatic = new UpdateScheduler(
            updater,
            new MemorySettingsStore(LauncherSettings.Default with { AutomaticUpdates = false }),
            null,
            null,
            new RecordingLauncherLog(),
            delays.Delay,
            UpdateSchedulerOptions.Default);

        await automatic.RunAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(new[] { true, false }, updater.InstallRequests);
    }

    [Fact]
    public async Task RollsBackAnUpdateThatFailsWithinTheWindow()
    {
        var updater = new FakeUpdater
        {
            Result = new ServerUpdateResult(ServerUpdateOutcome.Updated, "0.5.1", "Server updated to 0.5.1.", "0.5.0"),
        };
        var processManager = new FakeProcessManager();
        var window = new TaskCompletionSource();
        using var scheduler = new UpdateScheduler(
            updater,
            new MemorySettingsStore(LauncherSettings.Default),
            processManager,
            null,
            new RecordingLauncherLog(),
            (_, _) => window.Task,
            UpdateSchedulerOptions.Default);

        await scheduler.CheckNowAsync();

        processManager.Raise(ServerProcessState.Failed);

        await scheduler.RollbackWatch.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(new[] { "0.5.1" }, updater.RollBacks);
    }

    [Fact]
    public async Task KeepsAnUpdateThatStaysUpThroughTheWindow()
    {
        var updater = new FakeUpdater
        {
            Result = new ServerUpdateResult(ServerUpdateOutcome.Updated, "0.5.1", "Server updated to 0.5.1.", "0.5.0"),
        };
        var processManager = new FakeProcessManager();
        using var scheduler = new UpdateScheduler(
            updater,
            new MemorySettingsStore(LauncherSettings.Default),
            processManager,
            null,
            new RecordingLauncherLog(),
            (_, _) => Task.CompletedTask,
            UpdateSchedulerOptions.Default);

        await scheduler.CheckNowAsync();
        await scheduler.RollbackWatch.WaitAsync(TimeSpan.FromSeconds(10));

        processManager.Raise(ServerProcessState.Failed);

        Assert.Empty(updater.RollBacks);
    }

    [Fact]
    public async Task ChecksTheLauncherAfterTheServer()
    {
        var updater = new FakeUpdater();
        var selfUpdater = new FakeSelfUpdater();
        using var scheduler = new UpdateScheduler(
            updater,
            new MemorySettingsStore(LauncherSettings.Default with { AutomaticUpdates = false }),
            null,
            selfUpdater,
            new RecordingLauncherLog(),
            (_, _) => Task.CompletedTask,
            UpdateSchedulerOptions.Default);

        await scheduler.CheckNowAsync();

        Assert.Equal(new[] { true }, selfUpdater.DownloadRequests);
    }

    [Fact]
    public async Task ReportsEveryFinishedCheckAndRollback()
    {
        var updater = new FakeUpdater
        {
            Result = new ServerUpdateResult(ServerUpdateOutcome.Updated, "0.5.1", "Server updated to 0.5.1.", "0.5.0"),
        };
        var processManager = new FakeProcessManager();
        var finished = new List<ServerUpdateResult>();
        var window = new TaskCompletionSource();
        using var scheduler = new UpdateScheduler(
            updater,
            new MemorySettingsStore(LauncherSettings.Default),
            processManager,
            null,
            new RecordingLauncherLog(),
            (_, _) => window.Task,
            UpdateSchedulerOptions.Default);

        scheduler.UpdateFinished += (_, eventArguments) => finished.Add(eventArguments.Result);

        await scheduler.CheckNowAsync();

        processManager.Raise(ServerProcessState.Failed);

        await scheduler.RollbackWatch.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(
            new[]
            {
                new ServerUpdateResult(ServerUpdateOutcome.Updated, "0.5.1", "Server updated to 0.5.1.", "0.5.0"),
                new ServerUpdateResult(ServerUpdateOutcome.RolledBack, "0.5.0", null),
            },
            finished);
    }

    private static UpdateScheduler BuildScheduler(FakeUpdater updater, LauncherSettings settings) => new(
        updater,
        new MemorySettingsStore(settings),
        null,
        null,
        new RecordingLauncherLog(),
        (_, _) => Task.CompletedTask,
        UpdateSchedulerOptions.Default);

    private sealed class DelayRecorder
    {
        private readonly int stopAfter;

        public DelayRecorder(int stopAfter)
        {
            this.stopAfter = stopAfter;
        }

        public List<TimeSpan> Requested { get; } = new();

        public Task Delay(TimeSpan duration, CancellationToken cancellationToken)
        {
            Requested.Add(duration);

            if (Requested.Count > stopAfter)
            {
                throw new OperationCanceledException();
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FakeProcessManager : IServerProcessManager
    {
        public event EventHandler<ServerProcessStateChangedEventArgs>? StateChanged;

        public ServerProcessState State { get; private set; } = ServerProcessState.Running;

        public string StateDetail => string.Empty;

        public void Raise(ServerProcessState state)
        {
            State = state;
            StateChanged?.Invoke(this, new ServerProcessStateChangedEventArgs(state, string.Empty));
        }

        public Task RestartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeSelfUpdater : ILauncherSelfUpdater
    {
        public event EventHandler? ReadyVersionChanged
        {
            add { }
            remove { }
        }

        public List<bool> DownloadRequests { get; } = new();

        public string? ReadyVersion => null;

        public void ApplyOnExit()
        {
        }

        public Task CheckAsync(bool downloadUpdates, CancellationToken cancellationToken)
        {
            DownloadRequests.Add(downloadUpdates);

            return Task.CompletedTask;
        }

        public void RestartAfterExit()
        {
        }
    }

    private sealed class FakeUpdater : IServerUpdater
    {
        public List<bool> InstallRequests { get; } = new();

        public ServerUpdateResult Result { get; init; } =
            new(ServerUpdateOutcome.UpToDate, "0.5.0", "Server is up to date (0.5.0).");

        public List<string> RollBacks { get; } = new();

        public Task<ServerUpdateResult> RollBackAsync(string failedVersion, CancellationToken cancellationToken)
        {
            RollBacks.Add(failedVersion);

            return Task.FromResult(new ServerUpdateResult(ServerUpdateOutcome.RolledBack, "0.5.0", null));
        }

        public Task<ServerUpdateResult> UpdateIfNewerAsync(CancellationToken cancellationToken) =>
            UpdateIfNewerAsync(true, cancellationToken);

        public Task<ServerUpdateResult> UpdateIfNewerAsync(bool installUpdates, CancellationToken cancellationToken)
        {
            InstallRequests.Add(installUpdates);

            return Task.FromResult(Result);
        }
    }
}
