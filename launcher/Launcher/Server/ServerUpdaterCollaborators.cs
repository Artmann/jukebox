using Jukebox.Launcher.Logging;
using Jukebox.Launcher.Updates;

namespace Jukebox.Launcher.Server;

// The updater's optional collaborators. Leaving one out turns its feature
// off, which keeps tests focused on the part they exercise.
public sealed record ServerUpdaterCollaborators
{
    public static ServerUpdaterCollaborators None { get; } = new();

    // Spots an installed version whose executable has gone missing, so the
    // updater reinstalls it instead of calling it up to date.
    public IServerExecutableLocator? ExecutableLocator { get; init; }

    // Holds an update back while something is playing.
    public IPlaybackIdleGate? IdleGate { get; init; }

    public ILauncherLog? Log { get; init; }

    public IServerProcessGate? ProcessGate { get; init; }

    // Remembers skipped versions and when the last check ran.
    public IUpdateStateStore? StateStore { get; init; }
}
