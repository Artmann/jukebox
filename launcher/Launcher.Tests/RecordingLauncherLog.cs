using System.Collections.Generic;
using Jukebox.Launcher.Logging;

namespace Jukebox.Launcher.Tests;

internal sealed class RecordingLauncherLog : ILauncherLog
{
    private readonly object lockObject = new();

    public List<string> Errors { get; } = new();

    public List<string> Infos { get; } = new();

    public void Error(string message)
    {
        lock (lockObject)
        {
            Errors.Add(message);
        }
    }

    public void Info(string message)
    {
        lock (lockObject)
        {
            Infos.Add(message);
        }
    }
}
