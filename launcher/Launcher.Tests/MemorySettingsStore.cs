using System;
using Jukebox.Launcher.Settings;

namespace Jukebox.Launcher.Tests;

internal sealed class MemorySettingsStore : ILauncherSettingsStore
{
    public MemorySettingsStore(LauncherSettings settings)
    {
        Current = settings;
    }

    public event EventHandler<LauncherSettingsChangedEventArgs>? Changed;

    public LauncherSettings Current { get; private set; }

    public void Save(LauncherSettings settings)
    {
        var previous = Current;

        Current = settings;
        Changed?.Invoke(this, new LauncherSettingsChangedEventArgs(previous, settings));
    }
}
