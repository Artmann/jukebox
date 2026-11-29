using System;
using System.IO;

namespace Jukebox.Launcher;

// Every file the launcher owns lives under one per-user data directory:
//
//   Jukebox/
//     launcher.lock      single-instance lock
//     server.pid         PID of the supervised server
//     logs/launcher.log  launcher's own log
//     logs/server.log    server stdout and stderr
//     server/            installed server
public static class LauncherPaths
{
    public static string DataDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData);

            return Path.Combine(localAppData, "Jukebox");
        }

        if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            return Path.Combine(home, "Library", "Application Support", "Jukebox");
        }

        if (OperatingSystem.IsLinux())
        {
            var xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");

            if (string.IsNullOrWhiteSpace(xdgDataHome))
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                xdgDataHome = Path.Combine(home, ".local", "share");
            }

            return Path.Combine(xdgDataHome, "Jukebox");
        }

        throw new PlatformNotSupportedException(
            "Could not determine a data directory on this platform. "
            + "Set XDG_DATA_HOME (Linux) or use Windows/macOS.");
    }

    public static string InstallDirectory(string dataDirectory) =>
        Path.Combine(dataDirectory, "server");

    public static string LauncherLogPath(string dataDirectory) =>
        Path.Combine(dataDirectory, "logs", "launcher.log");

    public static string LockFilePath(string dataDirectory) =>
        Path.Combine(dataDirectory, "launcher.lock");

    public static string LogsDirectory(string dataDirectory) =>
        Path.Combine(dataDirectory, "logs");

    public static string SettingsPath(string dataDirectory) =>
        Path.Combine(dataDirectory, "launcher-settings.json");

    public static string UpdateStatePath(string dataDirectory) =>
        Path.Combine(dataDirectory, "update-state.json");
}
