using System.Threading;
using System.Threading.Tasks;

namespace Jukebox.Launcher.Updates;

public interface IPlaybackActivityProbe
{
    // The number of streams the server is serving, or null when the server
    // can't say, because it isn't running or is too old to have the endpoint.
    Task<int?> GetActiveStreamsAsync(CancellationToken cancellationToken);
}
