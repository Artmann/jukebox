using System;
using System.Globalization;
using System.IO;

namespace Jukebox.Launcher.Logging;

// The launcher is a GUI executable with no console, so anything written to
// stderr is lost. Everything worth knowing goes to logs/launcher.log instead,
// next to the server's log.
public sealed class FileLauncherLog : ILauncherLog
{
    public const long MaxSizeInBytes = 5 * 1024 * 1024;

    private readonly Func<DateTimeOffset> nowProvider;
    private readonly string path;
    private readonly object writeLock = new();

    public FileLauncherLog(string path)
        : this(path, () => DateTimeOffset.Now)
    {
    }

    public FileLauncherLog(string path, Func<DateTimeOffset> nowProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(nowProvider);

        this.path = path;
        this.nowProvider = nowProvider;
    }

    public void Error(string message) => Write("ERROR", message);

    public void Info(string message) => Write("INFO", message);

    private void RotateIfTooLarge()
    {
        var file = new FileInfo(path);

        if (file.Exists && file.Length > MaxSizeInBytes)
        {
            File.Move(path, path + ".old", overwrite: true);
        }
    }

    private void Write(string level, string message)
    {
        var timestamp = nowProvider().ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
        var line = $"{timestamp} {level} {message}{Environment.NewLine}";

        lock (writeLock)
        {
            try
            {
                var directory = Path.GetDirectoryName(path);

                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                RotateIfTooLarge();
                File.AppendAllText(path, line);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Logging must never take the launcher down. There is nowhere
                // else to report this, so the line is dropped.
            }
        }
    }
}
