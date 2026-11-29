namespace Jukebox.Launcher.Platform;

// The operating system features the tray menu and status window use. Each
// method logs an actionable error and returns false when it fails, so the
// caller can offer another way to do the same thing.
public interface IDesktopShell
{
    bool CopyText(string text);

    bool OpenFolder(string path);

    bool OpenUrl(string url);
}
