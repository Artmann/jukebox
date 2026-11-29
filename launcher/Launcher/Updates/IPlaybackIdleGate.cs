using System.Threading;
using System.Threading.Tasks;

namespace Jukebox.Launcher.Updates;

public interface IPlaybackIdleGate
{
    // Completes right away when nothing is playing. Otherwise it waits until
    // nothing has played for the idle period.
    Task WaitUntilIdleAsync(CancellationToken cancellationToken);
}
