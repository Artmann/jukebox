using System;
using System.IO;
using Jukebox.Launcher.Logging;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class FileLauncherLogTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 9, 30, 15, 250, TimeSpan.FromHours(1));

    [Fact]
    public void WritesTimestampedLinesAndCreatesTheDirectory()
    {
        using var workspace = new TempDirectory();
        var path = Path.Combine(workspace.Path, "logs", "launcher.log");
        var log = new FileLauncherLog(path, () => Now);

        log.Info("Launcher started.");
        log.Error("Something broke.");

        Assert.Equal(
            new[]
            {
                "2026-11-29 09:30:15.250 +01:00 INFO Launcher started.",
                "2026-11-29 09:30:15.250 +01:00 ERROR Something broke.",
            },
            File.ReadAllLines(path));
    }

    [Fact]
    public void RotatesToOldFileWhenTooLarge()
    {
        using var workspace = new TempDirectory();
        var path = Path.Combine(workspace.Path, "launcher.log");
        var log = new FileLauncherLog(path, () => Now);

        File.WriteAllText(path, new string('x', (int)FileLauncherLog.MaxSizeInBytes + 1));

        log.Info("After rotation.");

        Assert.Equal(
            new[] { "2026-11-29 09:30:15.250 +01:00 INFO After rotation." },
            File.ReadAllLines(path));
        Assert.Equal(FileLauncherLog.MaxSizeInBytes + 1, new FileInfo(path + ".old").Length);
    }
}
