using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Jukebox.Launcher.Tray;

// The Win32 calls behind WindowsTrayIcon: a hidden window that receives the
// tray icon's messages, the notification area itself, and popup menus.
[SupportedOSPlatform("windows")]
internal static class WindowsTrayNative
{
    public const int ClassAlreadyExistsError = 1410;
    public const uint IconFormatVersion = 0x00030000;
    public const int MenuDropAlignmentMetric = 40;
    public const int SmallIconMetric = 49;
    public const int LargeIconMetric = 11;

    public const uint ContextMenuMessage = 0x007B;
    public const uint NullMessage = 0x0000;
    public const uint SettingChangeMessage = 0x001A;
    public const uint TrayCallbackMessage = 0x8000 + 1;

    public const uint BalloonUserClickEvent = 0x0405;
    public const uint KeySelectEvent = 0x0401;
    public const uint SelectEvent = 0x0400;

    public const uint AddCommand = 0x0;
    public const uint DeleteCommand = 0x2;
    public const uint ModifyCommand = 0x1;
    public const uint SetVersionCommand = 0x4;
    public const uint NotifyIconVersion4 = 4;

    public const uint IconFlag = 0x2;
    public const uint InfoFlag = 0x10;
    public const uint MessageFlag = 0x1;
    public const uint ShowTipFlag = 0x80;
    public const uint TipFlag = 0x4;

    public const uint LargeBalloonIconFlag = 0x20;
    public const uint RespectQuietTimeFlag = 0x80;
    public const uint UserBalloonIconFlag = 0x4;

    public const uint CheckedMenuFlag = 0x8;
    public const uint GrayedMenuFlag = 0x1;
    public const uint SeparatorMenuFlag = 0x800;
    public const uint StringMenuFlag = 0x0;

    public const uint BottomAlignFlag = 0x20;
    public const uint LeftAlignFlag = 0x0;
    public const uint NoNotifyFlag = 0x80;
    public const uint ReturnCommandFlag = 0x100;
    public const uint RightAlignFlag = 0x8;
    public const uint RightButtonFlag = 0x2;

    public const uint PopupWindowStyle = 0x80000000;

    // Dark menus have no public API. Windows' own apps use these uxtheme
    // exports, which exist from Windows 10 1903 (build 18362) on.
    public const int DarkMenusMinimumBuild = 18362;
    public const int AllowDarkAppMode = 1;

    public delegate IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WindowClass
    {
        public uint Size;
        public uint Style;
        public IntPtr Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NotifyIconData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public IntPtr Icon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Tip;

        public uint State;
        public uint StateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Info;

        public uint Version;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string InfoTitle;

        public uint InfoFlags;
        public Guid Item;
        public IntPtr BalloonIcon;
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "AppendMenuW")]
    public static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr CreateIconFromResourceEx(
        byte[] data,
        uint size,
        bool isIcon,
        uint version,
        int width,
        int height,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")]
    public static extern IntPtr CreateWindowEx(
        uint extendedStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr parameter);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    public static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    public static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    public static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForSystem();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
    public static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetricsForDpi(int index, uint dpi);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    public static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "RegisterClassExW")]
    public static extern ushort RegisterClassEx(ref WindowClass windowClass);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "RegisterWindowMessageW")]
    public static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    public static extern bool SetMenuDefaultItem(IntPtr menu, uint item, uint byPosition);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    public static extern bool ShellNotifyIcon(uint command, ref NotifyIconData data);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr parameters);

    [DllImport("uxtheme.dll", EntryPoint = "#133")]
    public static extern bool AllowDarkModeForWindow(IntPtr window, bool allow);

    [DllImport("uxtheme.dll", EntryPoint = "#136")]
    public static extern void FlushMenuThemes();

    [DllImport("uxtheme.dll", EntryPoint = "#135")]
    public static extern int SetPreferredAppMode(int mode);
}
