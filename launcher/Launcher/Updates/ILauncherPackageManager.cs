using System.Threading;
using System.Threading.Tasks;

namespace Jukebox.Launcher.Updates;

// The installer's update API, kept behind an interface so the update rules
// in LauncherSelfUpdater can be tested without a real installation.
public interface ILauncherPackageManager
{
    // False for development builds and the bare archives, which weren't
    // installed by the Jukebox installer and can't update themselves.
    bool IsInstalled { get; }

    void ApplyAfterExit(bool restart);

    Task DownloadAsync(CancellationToken cancellationToken);

    // Returns the newer version that DownloadAsync would fetch, or null when
    // the launcher is up to date.
    Task<string?> FindUpdateAsync(CancellationToken cancellationToken);
}
