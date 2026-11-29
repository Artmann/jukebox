using Jukebox.Launcher.Logging;

namespace Jukebox.Launcher.Server;

public static class ServerInstallationFactory
{
    public static IServerInstallation Create(string dataDirectory, ILauncherLog log)
    {
        return new ServerInstallation(LauncherPaths.InstallDirectory(dataDirectory), log);
    }
}
