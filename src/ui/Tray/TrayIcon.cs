using System;

namespace Somike.Tray;

/// <summary>
/// The icon in the notification area. Identified by window and number, not by GUID: Windows ties a GUID to the path
/// of an unsigned program, so a GUID icon would fail to appear after the program moves.
/// </summary>
internal sealed unsafe class TrayIcon(nint window, uint callback) : IDisposable
{
    private const uint Id = 1;
    private nint icon;
    private (TrayState State, int Size, uint Color) shown;
    private string tip = "";

    public bool IsAdded { get; private set; }

    /// <summary>Adds the icon or updates it; does nothing when nothing changed.</summary>
    public bool Show(TrayState state, string tooltip)
    {
        var wanted = (state, TrayImage.Size, TrayImage.Color);
        if (IsAdded && wanted == shown && tooltip == tip) return true;
        var old = icon;
        if (icon == 0 || wanted != shown) icon = TrayImage.Create(state, wanted.Size, wanted.Color);
        (shown, tip) = (wanted, tooltip);
        var data = Data(Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP | Native.NIF_SHOWTIP);
        if (!IsAdded)
        {
            IsAdded = Native.ShellNotifyIcon(Native.NIM_ADD, data);
            data.Version = 4;
            if (IsAdded) Native.ShellNotifyIcon(Native.NIM_SETVERSION, data);
        }
        else Native.ShellNotifyIcon(Native.NIM_MODIFY, data);
        if (old != 0 && old != icon) Native.DestroyIcon(old);
        return IsAdded;
    }

    /// <summary>The taskbar was restarted and has forgotten the icon.</summary>
    public void Forget() => IsAdded = false;

    /// <summary>A Windows notification. Windows holds it back during games and do not disturb.</summary>
    public void Notify(string title, string text)
    {
        if (!IsAdded) return;
        var data = Data(Native.NIF_INFO);
        Copy(title, data.InfoTitle, 64);
        Copy(text, data.Info, 256);
        data.InfoFlags = Native.NIIF_RESPECT_QUIET_TIME;
        Native.ShellNotifyIcon(Native.NIM_MODIFY, data);
    }

    /// <summary>Where the icon is on screen; false while it does not exist.</summary>
    public bool TryGetRect(out NativeRect rect) =>
        Native.Shell_NotifyIconGetRect(new NotifyIconIdentifier { Size = (uint)sizeof(NotifyIconIdentifier), Window = window, Id = Id }, out rect) == 0;

    public void Dispose()
    {
        if (IsAdded) Native.ShellNotifyIcon(Native.NIM_DELETE, Data(0));
        IsAdded = false;
        if (icon != 0) Native.DestroyIcon(icon);
        icon = 0;
    }

    private NotifyIconData Data(uint flags)
    {
        var data = new NotifyIconData { Size = (uint)sizeof(NotifyIconData), Window = window, Id = Id, Flags = flags, CallbackMessage = callback, Icon = icon };
        Copy(tip, data.Tip, 128);
        return data;
    }

    private static void Copy(string text, char* target, int capacity)
    {
        if (text.Length >= capacity) text = string.Concat(text.AsSpan(0, capacity - 2), "\u2026");
        text.CopyTo(new Span<char>(target, capacity));
        target[text.Length] = '\0';
    }
}
