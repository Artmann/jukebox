namespace Jukebox.Launcher.Settings;

public sealed record LauncherSettings
{
    public static LauncherSettings Default { get; } = new();

    // Lets the scheduler install server updates on its own. A manual check
    // from the tray installs regardless.
    public bool AutomaticUpdates { get; init; } = true;

    // Set after the first time the browser was opened for the user, so the
    // launcher only does that on the very first run.
    public bool HasOpenedBrowser { get; init; }

    public int Port { get; init; } = 1990;

    public bool StartAtLogin { get; init; } = true;
}
