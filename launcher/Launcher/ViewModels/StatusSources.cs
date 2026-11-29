using System;
using Jukebox.Launcher.Network;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Settings;
using Jukebox.Launcher.Updates;

namespace Jukebox.Launcher.ViewModels;

// Where the status window gets its information. Anything left out is shown
// as unknown, which keeps tests focused on the part they exercise.
public sealed record StatusSources
{
    public static StatusSources None { get; } = new();

    public ILauncherActions? Actions { get; init; }

    public ILanAddressProvider? LanAddresses { get; init; }

    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.Now;

    public IServerProcessManager? ProcessManager { get; init; }

    public ILauncherSelfUpdater? SelfUpdater { get; init; }

    public IServerInstallation? ServerInstallation { get; init; }

    public ILauncherSettingsStore? Settings { get; init; }

    public IUpdateStatusBus? StatusBus { get; init; }
}
