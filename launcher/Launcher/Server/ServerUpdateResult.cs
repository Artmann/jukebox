namespace Jukebox.Launcher.Server;

public enum ServerUpdateOutcome
{
    UpToDate,
    Updated,
    NoAssetForPlatform,
    NoNetwork,
    Failed,
    RolledBack,
    Skipped,
    UpdateAvailable,
}

// PreviousVersion is the version an update replaced, kept so the update can
// be rolled back if the new version won't start.
public sealed record ServerUpdateResult(
    ServerUpdateOutcome Outcome,
    string? Version,
    string? Message,
    string? PreviousVersion = null);
