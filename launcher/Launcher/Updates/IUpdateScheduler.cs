using System;
using System.Threading.Tasks;
using Jukebox.Launcher.Server;

namespace Jukebox.Launcher.Updates;

public interface IUpdateScheduler
{
    event EventHandler<ServerUpdateFinishedEventArgs>? UpdateFinished;

    Task<ServerUpdateResult?> CheckNowAsync();
}
