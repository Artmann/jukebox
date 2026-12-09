using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Tray;
using Moq;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class TrayMenuTests
{
    private static readonly string[] defaultHeaders =
    {
        "Jukebox: Starting",
        "-",
        "Open Jukebox",
        "Copy address for other devices",
        "-",
        "Restart server",
        "Check for updates",
        "Open logs folder",
        "-",
        "Start Jukebox at login",
        "Status and settings",
        "Quit Jukebox",
    };

    [AvaloniaFact]
    public void TheAppRegistersATrayIconWithTheMenu()
    {
        var icons = TrayIcon.GetIcons(Application.Current ?? throw new System.InvalidOperationException());
        var trayIcon = Assert.Single(icons ?? new TrayIcons());

        Assert.Equal("Jukebox: Starting", trayIcon.ToolTipText);
        Assert.Equal(defaultHeaders, Headers(trayIcon.Menu));
    }

    [AvaloniaFact]
    public void ShowsTheServerStatusInTheFirstItem()
    {
        var menu = new TrayMenu(null);

        menu.Update(TrayStatus.From(ServerProcessState.Running, string.Empty, 1990));

        var statusItem = (NativeMenuItem)menu.Menu.Items[0];

        Assert.Equal("Jukebox: Running on port 1990", statusItem.Header);
        Assert.False(statusItem.IsEnabled);
    }

    [AvaloniaFact]
    public void OffersARestartOnlyWhileALauncherUpdateIsReady()
    {
        var menu = new TrayMenu(null);

        menu.SetReadyLauncherVersion("0.6.0");

        Assert.Equal(
            defaultHeaders.Take(1).Append("Restart to update to 0.6.0").Concat(defaultHeaders.Skip(1)),
            Headers(menu.Menu));

        menu.SetReadyLauncherVersion(null);

        Assert.Equal(defaultHeaders, Headers(menu.Menu));
    }

    [AvaloniaFact]
    public void ChecksStartAtLoginFromTheSavedSetting()
    {
        var menu = new TrayMenu(null);
        var item = menu.Menu.Items.OfType<NativeMenuItem>().Single(entry => entry.Header == "Start Jukebox at login");

        menu.SetStartAtLogin(true);

        Assert.Equal((NativeMenuItemToggleType.CheckBox, true), (item.ToggleType, item.IsChecked));

        menu.SetStartAtLogin(false);

        Assert.False(item.IsChecked);
    }

    [AvaloniaFact]
    public void OpensJukeboxFromTheDefaultItem()
    {
        var actions = new Mock<ILauncherActions>();
        var menu = new TrayMenu(actions.Object);

        Assert.Equal("Open Jukebox", menu.DefaultItem.Header);

        menu.DefaultItem.Command?.Execute(null);

        actions.Verify(launcherActions => launcherActions.OpenJukebox(), Times.Once);
    }

    // The Windows tray draws its own menu and can only run commands.
    [AvaloniaFact]
    public void GivesEveryClickableItemACommand()
    {
        var menu = new TrayMenu(null);

        menu.SetReadyLauncherVersion("0.6.0");

        var withoutCommand = menu.Menu.Items
            .OfType<NativeMenuItem>()
            .Where(item => item is not NativeMenuItemSeparator && item.IsEnabled && item.Command is null)
            .Select(item => item.Header);

        Assert.Equal(new string?[0], withoutCommand.ToArray());
    }

    private static string?[] Headers(NativeMenu? menu)
    {
        Assert.NotNull(menu);

        return menu.Items
            .Select(item => item is NativeMenuItemSeparator ? "-" : ((NativeMenuItem)item).Header)
            .ToArray();
    }
}
