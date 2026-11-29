namespace Jukebox.Launcher.Logging;

public interface ILauncherLog
{
    void Error(string message);

    void Info(string message);
}
