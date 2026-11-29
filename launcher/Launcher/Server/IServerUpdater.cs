using System.Threading;
using System.Threading.Tasks;

namespace Jukebox.Launcher.Server;

public interface IServerUpdater
{
    // Puts the previous version back after an update that won't start, and
    // skips the failed version until a newer one ships.
    Task<ServerUpdateResult> RollBackAsync(string failedVersion, CancellationToken cancellationToken);

    Task<ServerUpdateResult> UpdateIfNewerAsync(CancellationToken cancellationToken);

    // With installUpdates false, an installed server is only told about new
    // versions. A missing server is always installed.
    Task<ServerUpdateResult> UpdateIfNewerAsync(bool installUpdates, CancellationToken cancellationToken);
}
