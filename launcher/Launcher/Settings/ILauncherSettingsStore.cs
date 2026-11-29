using System;

namespace Jukebox.Launcher.Settings;

public interface ILauncherSettingsStore
{
    event EventHandler<LauncherSettingsChangedEventArgs>? Changed;

    LauncherSettings Current { get; }

    void Save(LauncherSettings settings);
}

public sealed class LauncherSettingsChangedEventArgs : EventArgs
{
    public LauncherSettingsChangedEventArgs(LauncherSettings previous, LauncherSettings current)
    {
        Current = current;
        Previous = previous;
    }

    public LauncherSettings Current { get; }

    public LauncherSettings Previous { get; }
}
