using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Jukebox.Launcher.Logging;
using Jukebox.Launcher.Notifications;
using static Jukebox.Launcher.Tray.WindowsTrayNative;

namespace Jukebox.Launcher.Tray;

// The tray icon on Windows, talking to the notification area directly.
// Avalonia draws its tray menu as one of its own windows, which is slow to
// open and doesn't look like the rest of Windows. A Win32 popup menu opens
// instantly and gets Windows 11's rounded corners, sizing and dark mode for
// free. Notifications go through the same icon, so they show up as regular
// Windows notifications and land in the notification center.
[SupportedOSPlatform("windows")]
public sealed class WindowsTrayIcon : ITrayIconHost, INotifier, IDisposable
{
    private const uint IconId = 1;
    private const string WindowClassName = "JukeboxLauncherTrayWindow";

    private readonly INotifier fallbackNotifier;
    private readonly Dictionary<TrayIconKind, IntPtr> icons = new();
    private readonly ILauncherLog log;
    private readonly WindowProcedure windowProcedure;

    private bool added;
    private IntPtr balloonIcon;
    private bool darkMenus;
    private TrayIconKind iconKind = TrayIconKind.Busy;
    private TrayMenu? menu;
    private Action? onClick;
    private Action? onNotificationClick;
    private uint taskbarCreatedMessage;
    private string toolTip = "Jukebox";
    private IntPtr window;

    public WindowsTrayIcon(INotifier fallbackNotifier, ILauncherLog log)
    {
        ArgumentNullException.ThrowIfNull(fallbackNotifier);
        ArgumentNullException.ThrowIfNull(log);

        this.fallbackNotifier = fallbackNotifier;
        this.log = log;

        // Kept in a field so the garbage collector can't free the delegate
        // while Windows still calls it.
        windowProcedure = OnWindowMessage;
    }

    // Creates the hidden window and adds the icon. Call on the UI thread,
    // because Avalonia's message loop is what delivers the icon's messages.
    public void Attach(TrayMenu trayMenu, Action onIconClick, Action onNotificationClicked)
    {
        ArgumentNullException.ThrowIfNull(trayMenu);
        ArgumentNullException.ThrowIfNull(onIconClick);
        ArgumentNullException.ThrowIfNull(onNotificationClicked);

        menu = trayMenu;
        onClick = onIconClick;
        onNotificationClick = onNotificationClicked;

        AllowDarkMenus();
        CreateWindow();
        taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
        AddIcon();
    }

    public void Dispose()
    {
        if (added)
        {
            var data = CreateData(0);

            ShellNotifyIcon(DeleteCommand, ref data);
            added = false;
        }

        if (window != IntPtr.Zero)
        {
            DestroyWindow(window);
            window = IntPtr.Zero;
        }

        foreach (var icon in icons.Values)
        {
            DestroyIcon(icon);
        }

        icons.Clear();

        if (balloonIcon != IntPtr.Zero)
        {
            DestroyIcon(balloonIcon);
            balloonIcon = IntPtr.Zero;
        }
    }

    public void SetIcon(TrayIconKind kind)
    {
        iconKind = kind;
        Modify(IconFlag);
    }

    public void SetToolTip(string text)
    {
        toolTip = text;
        Modify(TipFlag | ShowTipFlag);
    }

    public void Show(string title, string message)
    {
        Dispatcher.UIThread.Post(() => ShowNotification(title, message));
    }

    private static string Fit(string text, int capacity) => text.Length < capacity ? text : text[..(capacity - 2)] + "…";

    // Menu text treats & as a mnemonic marker, so a literal one is doubled.
    private static string MenuText(string? header) => (header ?? string.Empty).Replace("&", "&&");

    private static IntPtr LoadIcon(string name, int size)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://JukeboxLauncher/Assets/{name}.ico"));
        using var buffer = new MemoryStream();

        stream.CopyTo(buffer);

        var image = IconFile.SelectImage(buffer.ToArray(), size).ToArray();
        var icon = CreateIconFromResourceEx(image, (uint)image.Length, true, IconFormatVersion, size, size, 0);

        if (icon == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Windows couldn't load the {name} icon.");
        }

        return icon;
    }

    private void AddIcon()
    {
        var data = CreateData(MessageFlag | IconFlag | TipFlag | ShowTipFlag);

        // At login the launcher can start before Explorer has a taskbar.
        // Explorer broadcasts TaskbarCreated once it's up, and the icon is
        // added again then.
        if (!ShellNotifyIcon(AddCommand, ref data))
        {
            log.Info("The taskbar isn't ready yet. The tray icon appears once it is.");

            return;
        }

        data.Version = NotifyIconVersion4;
        ShellNotifyIcon(SetVersionCommand, ref data);
        added = true;
    }

    private void AllowDarkMenus()
    {
        if (Environment.OSVersion.Version.Build < DarkMenusMinimumBuild)
        {
            return;
        }

        try
        {
            SetPreferredAppMode(AllowDarkAppMode);
            FlushMenuThemes();
            darkMenus = true;
        }
        catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException)
        {
            log.Info($"The tray menu stays light because dark menus aren't available: {error.Message}");
        }
    }

    private NotifyIconData CreateData(uint flags)
    {
        return new NotifyIconData
        {
            CallbackMessage = TrayCallbackMessage,
            Flags = flags,
            Icon = (flags & IconFlag) != 0 ? Icon(iconKind) : IntPtr.Zero,
            Id = IconId,
            Info = string.Empty,
            InfoTitle = string.Empty,
            Size = (uint)Marshal.SizeOf<NotifyIconData>(),
            Tip = Fit(toolTip, 128),
            Window = window,
        };
    }

    private void CreateWindow()
    {
        var instance = GetModuleHandle(null);
        var windowClass = new WindowClass
        {
            ClassName = WindowClassName,
            Instance = instance,
            Procedure = Marshal.GetFunctionPointerForDelegate(windowProcedure),
            Size = (uint)Marshal.SizeOf<WindowClass>(),
        };

        if (RegisterClassEx(ref windowClass) == 0 && Marshal.GetLastWin32Error() != ClassAlreadyExistsError)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows couldn't register the tray icon's window.");
        }

        // A hidden popup rather than a message-only window, because only
        // top-level windows hear the TaskbarCreated broadcast.
        window = CreateWindowEx(0, WindowClassName, "Jukebox", PopupWindowStyle, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);

        if (window == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows couldn't create the tray icon's window.");
        }

        if (darkMenus)
        {
            AllowDarkModeForWindow(window, true);
        }
    }

    private void HandleTrayEvent(uint trayEvent, IntPtr wParam)
    {
        switch (trayEvent)
        {
            case SelectEvent:
            case KeySelectEvent:
                Dispatcher.UIThread.Post(() => onClick?.Invoke());
                break;
            case ContextMenuMessage:
                var position = wParam.ToInt64();

                ShowMenu((short)(position & 0xFFFF), (short)((position >> 16) & 0xFFFF));
                break;
            case BalloonUserClickEvent:
                Dispatcher.UIThread.Post(() => onNotificationClick?.Invoke());
                break;
        }
    }

    private IntPtr Icon(TrayIconKind kind)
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

        icon = LoadIcon(name, GetSystemMetricsForDpi(SmallIconMetric, GetDpiForSystem()));
        icons[kind] = icon;

        return icon;
    }

    private void Modify(uint flags)
    {
        if (!added)
        {
            return;
        }

        var data = CreateData(flags);

        ShellNotifyIcon(ModifyCommand, ref data);
    }

    // Exceptions can't cross back into Windows, so every message is guarded.
    private IntPtr OnWindowMessage(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (message == TrayCallbackMessage)
            {
                HandleTrayEvent((uint)(lParam.ToInt64() & 0xFFFF), wParam);

                return IntPtr.Zero;
            }

            if (message == taskbarCreatedMessage && taskbarCreatedMessage != 0)
            {
                added = false;
                AddIcon();

                return IntPtr.Zero;
            }

            // Switching between light and dark mode in Windows settings.
            if (message == SettingChangeMessage && darkMenus)
            {
                FlushMenuThemes();
            }
        }
        catch (Exception error)
        {
            log.Error($"The tray icon couldn't handle a click: {error.Message}. Try again, or restart Jukebox if it keeps happening.");
        }

        return DefWindowProc(handle, message, wParam, lParam);
    }

    private void ShowMenu(int x, int y)
    {
        if (menu is null)
        {
            return;
        }

        var items = new List<NativeMenuItem>();
        var handle = CreatePopupMenu();

        if (handle == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows couldn't create the tray menu.");
        }

        try
        {
            foreach (var entry in menu.Menu.Items)
            {
                if (entry is NativeMenuItemSeparator)
                {
                    AppendMenu(handle, SeparatorMenuFlag, UIntPtr.Zero, null);

                    continue;
                }

                if (entry is not NativeMenuItem item || !item.IsVisible)
                {
                    continue;
                }

                var checkedFlag = item.ToggleType == NativeMenuItemToggleType.CheckBox && item.IsChecked ? CheckedMenuFlag : 0;
                var grayedFlag = item.IsEnabled ? 0 : GrayedMenuFlag;

                items.Add(item);
                AppendMenu(handle, StringMenuFlag | checkedFlag | grayedFlag, (UIntPtr)items.Count, MenuText(item.Header));

                // Bold, like other tray menus, for what a left click does.
                if (ReferenceEquals(item, menu.DefaultItem))
                {
                    SetMenuDefaultItem(handle, (uint)items.Count, 0);
                }
            }

            var alignment = GetSystemMetrics(MenuDropAlignmentMetric) != 0 ? RightAlignFlag : LeftAlignFlag;
            var flags = ReturnCommandFlag | NoNotifyFlag | RightButtonFlag | BottomAlignFlag | alignment;

            // Without the foreground window, clicking elsewhere wouldn't
            // close the menu. The empty message afterwards is the documented
            // fix for the menu closing again straight away.
            SetForegroundWindow(window);

            var chosen = TrackPopupMenuEx(handle, flags, x, y, window, IntPtr.Zero);

            PostMessage(window, NullMessage, IntPtr.Zero, IntPtr.Zero);

            if (chosen > 0 && chosen <= items.Count)
            {
                var item = items[chosen - 1];

                Dispatcher.UIThread.Post(() => item.Command?.Execute(item.CommandParameter));
            }
        }
        finally
        {
            DestroyMenu(handle);
        }
    }

    private void ShowNotification(string title, string message)
    {
        if (!added)
        {
            fallbackNotifier.Show(title, message);

            return;
        }

        try
        {
            if (balloonIcon == IntPtr.Zero)
            {
                balloonIcon = LoadIcon("app-icon", GetSystemMetricsForDpi(LargeIconMetric, GetDpiForSystem()));
            }
        }
        catch (Exception error) when (error is Win32Exception or FormatException)
        {
            // Windows shows the tray icon in the notification instead.
            log.Error($"Couldn't load the notification icon: {error.Message}");
        }

        var data = CreateData(InfoFlag);

        data.BalloonIcon = balloonIcon;
        data.Info = Fit(message, 256);
        data.InfoFlags = balloonIcon == IntPtr.Zero
            ? RespectQuietTimeFlag
            : UserBalloonIconFlag | LargeBalloonIconFlag | RespectQuietTimeFlag;
        data.InfoTitle = Fit(title, 64);

        if (!ShellNotifyIcon(ModifyCommand, ref data))
        {
            fallbackNotifier.Show(title, message);
        }
    }
}
