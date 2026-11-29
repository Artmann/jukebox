using System;

namespace Jukebox.Launcher.Updates;

public sealed record UpdateState
{
    public static UpdateState Empty { get; } = new();

    public DateTimeOffset? LastCheckedAt { get; init; }

    // A server version that failed to start after an update. The updater
    // skips it until a newer release ships.
    public string? SkippedServerVersion { get; init; }
}
