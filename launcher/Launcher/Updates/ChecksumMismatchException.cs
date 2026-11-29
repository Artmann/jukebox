using System;

namespace Jukebox.Launcher.Updates;

public sealed class ChecksumMismatchException : Exception
{
    public ChecksumMismatchException(string message)
        : base(message)
    {
    }
}
