using System;
using Avalonia.Controls;
using Jukebox.Launcher.ViewModels;

namespace Jukebox.Launcher.Tray;

// The tray icon's menu. It's built in code so the status line, the start at
// login check mark and the launcher update item can change at runtime.
public sealed class TrayMenu
{
    private readonly ILauncherActions? actions;
    private readonly NativeMenuItem openItem;
    private readonly NativeMenuItem restartToUpdateItem;
    private readonly NativeMenuItem startAtLoginItem;
    private readonly NativeMenuItem statusItem;

    public TrayMenu(ILauncherActions? actions)
    {
        this.actions = actions;

        statusItem = new NativeMenuItem("Jukebox: Starting") { IsEnabled = false };
        openItem = CreateItem("Open Jukebox", () => this.actions?.OpenJukebox());
        restartToUpdateItem = CreateItem("Restart to update", () => this.actions?.RestartToUpdate());
        startAtLoginItem = CreateItem("Start Jukebox at login", () => this.actions?.ToggleStartAtLogin());
        startAtLoginItem.ToggleType = NativeMenuItemToggleType.CheckBox;

        Menu = new NativeMenu();
        Rebuild(showRestartToUpdate: false);
    }

    // What a left click on the icon does, which Windows shows in bold.
    public NativeMenuItem DefaultItem => openItem;

    public NativeMenu Menu { get; }

    public void SetReadyLauncherVersion(string? version)
    {
        if (version is not null)
        {
            restartToUpdateItem.Header = $"Restart to update to {version}";
        }

        var visible = Menu.Items.Contains(restartToUpdateItem);

        if (visible != (version is not null))
        {
            Rebuild(showRestartToUpdate: version is not null);
        }
    }

    // Called with the saved setting after every change. Platforms disagree on
    // whether clicking a check mark item flips it, so the menu never decides.
    public void SetStartAtLogin(bool enabled) => startAtLoginItem.IsChecked = enabled;

    public void Update(TrayStatus status) => statusItem.Header = $"Jukebox: {status.Headline}";

    private static NativeMenuItem CreateItem(string header, Action onClick)
    {
        // A command rather than the Click event, because the Windows tray
        // draws its own menu from these items and can run a command but
        // can't raise Click.
        return new NativeMenuItem(header) { Command = new RelayCommand(onClick) };
    }

    private void Rebuild(bool showRestartToUpdate)
    {
        Menu.Items.Clear();
        Menu.Items.Add(statusItem);

        if (showRestartToUpdate)
        {
            Menu.Items.Add(restartToUpdateItem);
        }

        Menu.Items.Add(new NativeMenuItemSeparator());
        Menu.Items.Add(openItem);
        Menu.Items.Add(CreateItem("Copy address for other devices", CopyLanAddress));
        Menu.Items.Add(new NativeMenuItemSeparator());
        Menu.Items.Add(CreateItem("Restart server", () => _ = actions?.RestartServer()));
        Menu.Items.Add(CreateItem("Check for updates", () => _ = actions?.CheckForUpdates()));
        Menu.Items.Add(CreateItem("Open logs folder", () => actions?.OpenLogsFolder()));
        Menu.Items.Add(new NativeMenuItemSeparator());
        Menu.Items.Add(startAtLoginItem);
        Menu.Items.Add(CreateItem("Status and settings", () => actions?.ShowStatus()));
        Menu.Items.Add(CreateItem("Quit Jukebox", () => actions?.Quit()));
    }

    private void CopyLanAddress()
    {
        if (actions is null)
        {
            return;
        }

        if (!actions.CopyLanAddress())
        {
            actions.ShowStatus();
        }
    }
}
