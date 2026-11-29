using System;
using Jukebox.Launcher.Server;

namespace Jukebox.Launcher.Updates;

public sealed class ServerUpdateFinishedEventArgs : EventArgs
{
    public ServerUpdateFinishedEventArgs(ServerUpdateResult result)
    {
        Result = result;
    }

    public ServerUpdateResult Result { get; }
}
