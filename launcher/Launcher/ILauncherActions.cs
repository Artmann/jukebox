using System.Threading.Tasks;

namespace Jukebox.Launcher;

// Everything the tray menu and the status window can ask the launcher to do.
public interface ILauncherActions
{
    Task CheckForUpdates();

    // Copies the address other devices use. Returns false when it couldn't,
    // and the status window opens so the address can be copied by hand.
    bool CopyLanAddress();

    bool CopyText(string text);

    void OpenJukebox();

    void OpenLogsFolder();

    void Quit();

    Task RestartServer();

    void RestartToUpdate();

    void ShowStatus();

    void ToggleStartAtLogin();
}
