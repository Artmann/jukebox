using System;
using System.Threading;
using System.Threading.Tasks;

namespace Jukebox.Launcher.Updates;

public interface ILauncherSelfUpdater
{
    event EventHandler? ReadyVersionChanged;

    // The launcher version that has been downloaded and is waiting for a
    // restart, or null when there is none.
    string? ReadyVersion { get; }

    // Applies a downloaded update when the launcher quits normally.
    void ApplyOnExit();

    // Quits, installs the downloaded update and starts the new launcher.
    void ApplyAndRestart();

    Task CheckAsync(bool downloadUpdates, CancellationToken cancellationToken);
}
