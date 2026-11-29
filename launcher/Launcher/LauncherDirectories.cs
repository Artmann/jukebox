namespace Jukebox.Launcher;

// The data directory this launcher was started with, registered so the UI
// can open folders inside it without asking the platform again.
public sealed record LauncherDirectories(string Data)
{
    public string Logs => LauncherPaths.LogsDirectory(Data);
}
