using System.Threading;
using System.Threading.Tasks;

namespace Jukebox.Launcher.Server;

// Answers questions about the server's port from the outside, so the launcher
// can tell "process spawned" apart from "server actually serving requests".
public interface IServerProbe
{
    Task<bool> IsPortInUseAsync(int port, CancellationToken cancellationToken);

    Task<bool> RespondsAsync(int port, CancellationToken cancellationToken);
}
