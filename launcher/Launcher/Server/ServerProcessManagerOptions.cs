using System;

namespace Jukebox.Launcher.Server;

public sealed record ServerProcessManagerOptions
{
    public static ServerProcessManagerOptions Default { get; } = new();

    // How often the launcher asks a starting server whether it is up yet.
    public TimeSpan HealthPollInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    // The port the launcher tells the server to listen on and probes.
    public int Port { get; init; } = 1990;

    // A first boot runs database migrations, so this is generous.
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromMinutes(2);

    // How long the server gets to shut down on its own before it is killed.
    public TimeSpan StopGracePeriod { get; init; } = TimeSpan.FromSeconds(5);
}
