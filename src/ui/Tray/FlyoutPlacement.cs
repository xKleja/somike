using System;

namespace Somike.Tray;

/// <summary>Where the flyout goes: over its icon, inside the screen, on the taskbar's side.</summary>
internal static class FlyoutPlacement
{
    /// <summary>
    /// All values in physical pixels. <paramref name="taskbar"/> is the taskbar on this monitor, empty if there is none;
    /// it matters when the taskbar hides itself, because then the work area includes it.
    /// </summary>
    public static NativeRect Compute(NativeRect icon, NativeRect monitor, NativeRect work, NativeRect taskbar, int width, int height, int margin)
    {
        var area = work;
        var edge = Edge(monitor, work, taskbar);
        if (taskbar.Width > 0 && taskbar.Height > 0)
            switch (edge)
            {
                case 'L': area.Left = Math.Max(area.Left, monitor.Left + taskbar.Width); break;
                case 'T': area.Top = Math.Max(area.Top, monitor.Top + taskbar.Height); break;
                case 'R': area.Right = Math.Min(area.Right, monitor.Right - taskbar.Width); break;
                default: area.Bottom = Math.Min(area.Bottom, monitor.Bottom - taskbar.Height); break;
            }
        height = Math.Min(height, area.Height - 2 * margin);
        int minX = area.Left + margin, maxX = Math.Max(minX, area.Right - margin - width);
        int minY = area.Top + margin, maxY = Math.Max(minY, area.Bottom - margin - height);
        var x = Math.Clamp(edge switch { 'L' => minX, 'R' => maxX, _ => (icon.Left + icon.Right - width) / 2 }, minX, maxX);
        var y = Math.Clamp(edge switch { 'T' => minY, 'B' => maxY, _ => (icon.Top + icon.Bottom - height) / 2 }, minY, maxY);
        return new NativeRect { Left = x, Top = y, Right = x + width, Bottom = y + height };
    }

    /// <summary>Asks Windows about the screen around the icon.</summary>
    public static unsafe (NativeRect Monitor, NativeRect Work, NativeRect Taskbar, double Scale) Screen(NativeRect icon)
    {
        const uint nearest = 2, taskbarPosition = 5;
        var screen = Native.MonitorFromRect(icon, nearest);
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        Native.GetMonitorInfo(screen, ref info);
        var scale = Native.GetDpiForMonitor(screen, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
        var bar = new AppBarData { Size = (uint)sizeof(AppBarData) };
        var here = Native.SHAppBarMessage(taskbarPosition, ref bar) != 0 && Native.MonitorFromRect(bar.Rect, nearest) == screen;
        return (info.Monitor, info.Work, here ? bar.Rect : default, scale);
    }

    private static char Edge(NativeRect monitor, NativeRect work, NativeRect taskbar)
    {
        if (taskbar.Width > 0 && taskbar.Height > 0)
            return taskbar.Width >= taskbar.Height
                ? taskbar.Top + taskbar.Bottom < monitor.Top + monitor.Bottom ? 'T' : 'B'
                : taskbar.Left + taskbar.Right < monitor.Left + monitor.Right ? 'L' : 'R';
        int left = work.Left - monitor.Left, top = work.Top - monitor.Top, right = monitor.Right - work.Right, bottom = monitor.Bottom - work.Bottom;
        var most = Math.Max(Math.Max(left, top), Math.Max(right, bottom));
        return most == bottom ? 'B' : most == top ? 'T' : most == left ? 'L' : 'R';
    }
}
