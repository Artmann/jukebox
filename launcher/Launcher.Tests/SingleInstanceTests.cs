using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Logging;
using Jukebox.Launcher.SingleInstance;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class SingleInstanceTests
{
    [Fact]
    public void SecondLockAttemptFailsWhileTheFirstIsHeld()
    {
        using var workspace = new TempDirectory();
        var lockPath = Path.Combine(workspace.Path, "data", "launcher.lock");

        using var first = SingleInstanceLock.TryAcquire(lockPath);
        using var second = SingleInstanceLock.TryAcquire(lockPath);

        Assert.NotNull(first);
        Assert.Null(second);
    }

    [Fact]
    public void LockCanBeTakenAgainAfterRelease()
    {
        using var workspace = new TempDirectory();
        var lockPath = Path.Combine(workspace.Path, "launcher.lock");

        SingleInstanceLock.TryAcquire(lockPath)?.Dispose();

        using var again = SingleInstanceLock.TryAcquire(lockPath);

        Assert.NotNull(again);
    }

    [Fact]
    public async Task SignalFromSecondLaunchRaisesActivated()
    {
        var pipeName = $"jukebox-launcher-test-{Guid.NewGuid():N}";
        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var channel = new InstanceActivationChannel(pipeName, NullLauncherLog.Instance);

        channel.Activated += (_, _) => activated.TrySetResult();
        channel.Start();

        Assert.True(InstanceActivationChannel.TrySignalRunningInstance(pipeName, TimeSpan.FromSeconds(5)));

        await activated.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // The listener keeps accepting after the first connection.
        var activatedAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        channel.Activated += (_, _) => activatedAgain.TrySetResult();

        Assert.True(InstanceActivationChannel.TrySignalRunningInstance(pipeName, TimeSpan.FromSeconds(5)));

        await activatedAgain.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void SignalReturnsFalseWhenNobodyIsListening()
    {
        var pipeName = $"jukebox-launcher-test-{Guid.NewGuid():N}";

        Assert.False(InstanceActivationChannel.TrySignalRunningInstance(pipeName, TimeSpan.FromMilliseconds(200)));
    }
}
