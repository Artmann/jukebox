namespace Jukebox.Launcher.Logging;

public sealed class NullLauncherLog : ILauncherLog
{
    public static NullLauncherLog Instance { get; } = new();

    public void Error(string message)
    {
    }

    public void Info(string message)
    {
    }
}
