using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Jukebox.Launcher.Tray;

// Windows picks the right size out of an .ico for the taskbar's DPI, while
// macOS and Linux tray hosts expect a plain image.
public sealed class TrayIconImages
{
    private readonly Dictionary<TrayIconKind, WindowIcon> icons = new();

    public WindowIcon Get(TrayIconKind kind)
    {
        if (icons.TryGetValue(kind, out var icon))
        {
            return icon;
        }

        var name = kind switch
        {
            TrayIconKind.Busy => "tray-busy",
            TrayIconKind.Error => "tray-error",
            _ => "tray-running",
        };
        var extension = OperatingSystem.IsWindows() ? "ico" : "png";
        using var stream = AssetLoader.Open(new Uri($"avares://JukeboxLauncher/Assets/{name}.{extension}"));

        icon = new WindowIcon(stream);
        icons[kind] = icon;

        return icon;
    }
}
