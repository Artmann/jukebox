namespace Jukebox.Launcher.Tray;

// Whatever puts the launcher's icon in the system tray: the notification
// area on Windows, or Avalonia's tray icon on macOS and Linux.
public interface ITrayIconHost
{
    void SetIcon(TrayIconKind kind);

    void SetToolTip(string text);
}
