using System;

namespace Jukebox.Launcher.Updates;

public interface IUpdateStatusBus
{
    DateTimeOffset? LastCheckedAt { get; }

    LatestRelease? LatestServer { get; }

    string Status { get; }

    event EventHandler<UpdateStatusChangedEventArgs>? StatusChanged;

    event EventHandler<LatestServerChangedEventArgs>? LatestServerChanged;

    void Publish(string status);

    // Recorded before the status that reports the check's result, so a
    // StatusChanged handler already sees the new time.
    void SetLastChecked(DateTimeOffset checkedAt);

    void SetLatestServer(LatestRelease release);
}

public sealed class UpdateStatusChangedEventArgs : EventArgs
{
    public UpdateStatusChangedEventArgs(string status)
    {
        Status = status;
    }

    public string Status { get; }
}

public sealed class LatestServerChangedEventArgs : EventArgs
{
    public LatestServerChangedEventArgs(LatestRelease latest)
    {
        Latest = latest;
    }

    public LatestRelease Latest { get; }
}
