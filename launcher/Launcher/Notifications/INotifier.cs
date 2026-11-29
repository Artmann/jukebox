namespace Jukebox.Launcher.Notifications;

public interface INotifier
{
    // Shows a short message near the tray. Safe to call from any thread.
    void Show(string title, string message);
}
