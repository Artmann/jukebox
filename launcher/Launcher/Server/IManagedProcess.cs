using System;
using System.Threading;
using System.Threading.Tasks;

namespace Jukebox.Launcher.Server;

public interface IManagedProcess : IDisposable
{
    int Id { get; }

    void Kill();

    // Asks the process to shut down on its own. Returns false when no request
    // could be delivered, in which case the caller should kill it right away.
    bool RequestGracefulExit();

    Task<int> WaitForExitAsync(CancellationToken cancellationToken);
}
