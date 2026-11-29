using System;
using System.Threading.Tasks;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Updates;

namespace Jukebox.Launcher.Tests;

internal sealed class FakeUpdateScheduler : IUpdateScheduler
{
    public event EventHandler<ServerUpdateFinishedEventArgs>? UpdateFinished;

    public int Checks { get; private set; }

    public Task<ServerUpdateResult?> CheckNowAsync()
    {
        Checks++;

        return Task.FromResult<ServerUpdateResult?>(null);
    }

    public void Finish(ServerUpdateResult result) =>
        UpdateFinished?.Invoke(this, new ServerUpdateFinishedEventArgs(result));
}
