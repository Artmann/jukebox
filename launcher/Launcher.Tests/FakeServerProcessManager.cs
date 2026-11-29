using System;
using System.Threading;
using System.Threading.Tasks;
using Jukebox.Launcher.Server;

namespace Jukebox.Launcher.Tests;

internal sealed class FakeServerProcessManager : IServerProcessManager
{
    public FakeServerProcessManager(ServerProcessState state, string stateDetail)
    {
        State = state;
        StateDetail = stateDetail;
    }

    public event EventHandler<ServerProcessStateChangedEventArgs>? StateChanged;

    public int Restarts { get; private set; }

    public ServerProcessState State { get; private set; }

    public string StateDetail { get; private set; }

    public void Raise(ServerProcessState state, string detail)
    {
        State = state;
        StateDetail = detail;
        StateChanged?.Invoke(this, new ServerProcessStateChangedEventArgs(state, detail));
    }

    public Task RestartAsync(CancellationToken cancellationToken)
    {
        Restarts++;

        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
