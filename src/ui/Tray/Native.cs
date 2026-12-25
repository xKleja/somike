using System;
using System.Runtime.InteropServices;

namespace Somike.Tray;

[StructLayout(LayoutKind.Sequential)]
internal struct NativeRect
{
    public int Left, Top, Right, Bottom;
    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WindowClass
{
    public uint Size, Style;
    public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> WndProc;
    public int ClassExtra, WindowExtra;
    public nint Instance, Icon, Cursor, Background;
    public char* MenuName, ClassName;
    public nint SmallIcon;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NotifyIconData
{
    public uint Size;
    public nint Window;
    public uint Id, Flags, CallbackMessage;
    public nint Icon;
    public fixed char Tip[128];
    public uint State, StateMask;
    public fixed char Info[256];
    public uint Version;
    public fixed char InfoTitle[64];
    public uint InfoFlags;
    public Guid Guid;
    public nint BalloonIcon;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NotifyIconIdentifier
{
    public uint Size;
    public nint Window;
    public uint Id;
    public Guid Guid;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MonitorInfo
{
    public uint Size;
    public NativeRect Monitor, Work;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct AppBarData
{
    public uint Size;
    public nint Window;
    public uint CallbackMessage, Edge;
    public NativeRect Rect;
    public nint Param;
}

[StructLayout(LayoutKind.Sequential)]
internal struct HighContrast
{
    public uint Size, Flags;
    public nint Scheme;
}

/// <summary>The Win32 calls behind the tray icon, its menu and the hidden window that receives their messages.</summary>
internal static unsafe partial class Native
{
    public const uint WM_NULL = 0, WM_CLOSE = 0x10, WM_QUERYENDSESSION = 0x11, WM_ENDSESSION = 0x16, WM_SETTINGCHANGE = 0x1A,
        WM_CONTEXTMENU = 0x7B, WM_DISPLAYCHANGE = 0x7E, WM_LBUTTONDOWN = 0x201, WM_LBUTTONDBLCLK = 0x203, WM_USER = 0x400, WM_THEMECHANGED = 0x31A, WM_APP = 0x8000;
    public const uint NIN_SELECT = WM_USER, NIN_KEYSELECT = WM_USER + 1, NIN_BALLOONUSERCLICK = WM_USER + 5;
    public const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    public const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
    public const uint NIIF_RESPECT_QUIET_TIME = 0x80;
    public const uint MF_GRAYED = 1, MF_CHECKED = 8, MF_POPUP = 0x10, MF_SEPARATOR = 0x800, MFT_RADIOCHECK = 0x200;
    public const uint TPM_RIGHTBUTTON = 2, TPM_NONOTIFY = 0x80, TPM_RETURNCMD = 0x100;
    public const uint MB_ICONERROR = 0x10, MB_SETFOREGROUND = 0x10000;

    [LibraryImport("user32", EntryPoint = "RegisterClassExW", SetLastError = true)] public static partial ushort RegisterClassEx(in WindowClass c);
    [LibraryImport("user32", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool DestroyWindow(nint window);
    [LibraryImport("user32", EntryPoint = "DefWindowProcW")] public static partial nint DefWindowProc(nint window, uint message, nint w, nint l);
    [LibraryImport("user32", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)] public static partial uint RegisterWindowMessage(string name);
    [LibraryImport("user32", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)] public static partial nint FindWindow(string className, string? title);
    [LibraryImport("user32", EntryPoint = "PostMessageW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool PostMessage(nint window, uint message, nint w, nint l);
    [LibraryImport("user32")] public static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool AllowSetForegroundWindow(uint process);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32", EntryPoint = "LoadImageW", StringMarshalling = StringMarshalling.Utf16)] public static partial nint LoadImage(nint instance, string name, uint type, int width, int height, uint flags);
    [LibraryImport("user32", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtr(nint window, int index, nint value);
    [LibraryImport("user32", EntryPoint = "SendMessageTimeoutW")] public static partial nint SendMessageTimeout(nint window, uint message, nint w, nint l, uint flags, uint timeout, out nint result);
    [LibraryImport("user32")] public static partial int ChangeWindowMessageFilterEx(nint window, uint message, uint action, nint info);

    /// <summary>Ends the process at once, without taking anything apart. For the end of a run, when all is saved.</summary>
    public static void EndProcess(int exitCode) => TerminateProcess(GetCurrentProcess(), (uint)exitCode);

    /// <summary>
    /// A tool window has no taskbar button and no place in Alt+Tab. Set by hand, because AppWindow.IsShownInSwitchers
    /// leaves this style out. Does nothing when the style is right already.
    /// </summary>
    public static void SetToolWindow(nint window, bool on)
    {
        const int extendedStyle = -20;
        const nint toolWindow = 0x80, appWindow = 0x40000;
        var old = GetWindowLongPtr(window, extendedStyle);
        var wanted = on ? (old | toolWindow) & ~appWindow : old & ~toolWindow;
        if (wanted != old) SetWindowLongPtr(window, extendedStyle, wanted);
    }
    [LibraryImport("kernel32")] public static partial nint GetCurrentProcess();
    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool TerminateProcess(nint process, uint exitCode);
    [LibraryImport("user32")] public static partial uint GetDpiForWindow(nint window);
    [LibraryImport("user32")] public static partial int GetSystemMetricsForDpi(int index, uint dpi);
    [LibraryImport("user32")] public static partial uint GetSysColor(int index);
    [LibraryImport("user32", EntryPoint = "SystemParametersInfoW")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SystemParametersInfo(uint action, uint size, ref HighContrast value, uint flags);
    [LibraryImport("user32")] public static partial nint CreateIconFromResourceEx(ReadOnlySpan<byte> bits, uint length, int icon, uint version, int width, int height, uint flags);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool DestroyIcon(nint icon);
    [LibraryImport("user32")] public static partial nint MonitorFromRect(in NativeRect rect, uint flags);
    [LibraryImport("user32", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [LibraryImport("shcore")] public static partial int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [LibraryImport("shell32", EntryPoint = "Shell_NotifyIconW")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool ShellNotifyIcon(uint message, in NotifyIconData data);
    [LibraryImport("shell32")] public static partial int Shell_NotifyIconGetRect(in NotifyIconIdentifier id, out NativeRect rect);
    [LibraryImport("shell32")] public static partial nint SHAppBarMessage(uint message, ref AppBarData data);
    [LibraryImport("user32")] public static partial nint CreatePopupMenu();
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool DestroyMenu(nint menu);
    [LibraryImport("user32", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool AppendMenu(nint menu, uint flags, nint id, string? text);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetMenuDefaultItem(nint menu, uint item, uint byPosition);
    [LibraryImport("user32")] public static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint area);
    [LibraryImport("user32", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)] public static partial int MessageBox(nint owner, string text, string caption, uint type);

    /// <summary>
    /// Adds or removes the taskbar button of a window that is open. The taskbar looks at the window style only when a
    /// window appears; ITaskbarList saves hiding and showing it, which would flicker.
    /// </summary>
    public static void SetTaskbarButton(nint window, bool on)
    {
        const uint inProcess = 1;
        Guid taskbarList = new("56FDF344-FD6D-11D0-958A-006097C9A090"), id = new("56FDF342-FD6D-11D0-958A-006097C9A090");
        if (CoCreateInstance(taskbarList, 0, inProcess, id, out var list) != 0) return;
        // IUnknown has three methods, then HrInit, AddTab, DeleteTab.
        var methods = *(nint**)list;
        if (((delegate* unmanaged[Stdcall]<nint, int>)methods[3])(list) == 0)
            _ = ((delegate* unmanaged[Stdcall]<nint, nint, int>)methods[on ? 4 : 5])(list, window);
        _ = ((delegate* unmanaged[Stdcall]<nint, uint>)methods[2])(list);
    }

    [LibraryImport("ole32")] private static partial int CoCreateInstance(in Guid type, nint outer, uint context, in Guid id, out nint instance);

    /// <summary>
    /// Lets classic menus follow the dark theme. uxtheme exports this by number only (1903 and later); without it
    /// the menu is simply light.
    /// </summary>
    public static void AllowDarkMenus()
    {
        if (!NativeLibrary.TryLoad("uxtheme", typeof(Native).Assembly, DllImportSearchPath.System32, out var library)) return;
        var setPreferredAppMode = (delegate* unmanaged[Stdcall]<int, int>)GetProcAddress(library, 135);
        if (setPreferredAppMode != null) _ = setPreferredAppMode(1);
    }

    [LibraryImport("kernel32", EntryPoint = "GetProcAddress")] private static partial nint GetProcAddress(nint module, nint ordinal);
}
