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

    // Hands a downloaded update to the installer, which applies it once this
    // process has exited. Called after the server has stopped.
    void ApplyOnExit();

    Task CheckAsync(bool downloadUpdates, CancellationToken cancellationToken);

    // Starts the new launcher after the update is applied. The caller then
    // quits normally, so the server is stopped before anything is replaced.
    void RestartAfterExit();
}
