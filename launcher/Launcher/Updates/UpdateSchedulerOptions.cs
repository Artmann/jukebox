using System;

namespace Jukebox.Launcher.Updates;

public sealed record UpdateSchedulerOptions
{
    public static UpdateSchedulerOptions Default { get; } = new();

    public TimeSpan CheckInterval { get; init; } = TimeSpan.FromHours(6);

    // An update that fails within this long after installing is rolled back.
    public TimeSpan RollbackWindow { get; init; } = TimeSpan.FromMinutes(5);
}
