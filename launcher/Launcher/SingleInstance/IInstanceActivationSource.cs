using System;

namespace Jukebox.Launcher.SingleInstance;

// Raised when the user launches Jukebox again while it is already running.
// The running instance responds by showing its window.
public interface IInstanceActivationSource
{
    event EventHandler? Activated;
}
