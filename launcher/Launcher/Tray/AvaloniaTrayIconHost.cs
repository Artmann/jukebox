using System;
using Avalonia;
using Avalonia.Controls;

namespace Jukebox.Launcher.Tray;

// Avalonia's tray icon, which uses the native menu bar extras on macOS and
// the StatusNotifierItem protocol on Linux.
public sealed class AvaloniaTrayIconHost : ITrayIconHost
{
    private readonly TrayIconImages images = new();
    private readonly TrayIcon trayIcon;

    public AvaloniaTrayIconHost(Application application, TrayMenu menu, Action onClick)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(onClick);

        trayIcon = new TrayIcon
        {
            Icon = images.Get(TrayIconKind.Busy),
            Menu = menu.Menu,
            ToolTipText = "Jukebox: Starting",
        };

        // A left click opens Jukebox on Linux. macOS shows the menu instead
        // and never raises Clicked.
        trayIcon.Clicked += (_, _) => onClick();

        TrayIcon.SetIcons(application, new TrayIcons { trayIcon });
    }

    public void SetIcon(TrayIconKind kind) => trayIcon.Icon = images.Get(kind);

    public void SetToolTip(string text) => trayIcon.ToolTipText = text;
}
