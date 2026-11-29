using System;
using System.IO;

namespace Jukebox.Launcher.SingleInstance;

// Held for the launcher's whole lifetime. Opening the lock file with
// FileShare.None is exclusive on Windows and takes an flock on macOS and
// Linux, and the OS releases it if the launcher crashes, so a stale lock can
// never block the next launch.
public sealed class SingleInstanceLock : IDisposable
{
    private readonly FileStream stream;

    private SingleInstanceLock(FileStream stream)
    {
        this.stream = stream;
    }

    public static SingleInstanceLock? TryAcquire(string lockFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lockFilePath);

        var directory = Path.GetDirectoryName(lockFilePath);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        try
        {
            var stream = new FileStream(
                lockFilePath,
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None);

            return new SingleInstanceLock(stream);
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void Dispose() => stream.Dispose();
}
