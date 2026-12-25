using System;
using System.IO;
using Microsoft.Win32;

namespace Somike.Tray;

internal enum TrayState { Idle, Waiting, Live, Problem }

/// <summary>An HICON with the exact size and colour the taskbar needs, from the microphone symbols of Windows itself.</summary>
internal static class TrayImage
{
    /// <summary>The Windows names: Microphone, MicSleep, MicOn, MicError.</summary>
    public static char Symbol(TrayState state) => state switch
    {
        TrayState.Waiting => '\uEC55',
        TrayState.Live => '\uEC71',
        TrayState.Problem => '\uEC56',
        _ => '\uE720',
    };

    /// <summary>Pixels of a small icon on the taskbar's own monitor.</summary>
    public static int Size
    {
        get
        {
            const int smallIconWidth = 49;
            var taskbar = Native.FindWindow("Shell_TrayWnd", null);
            var dpi = taskbar == 0 ? 0 : Native.GetDpiForWindow(taskbar);
            return Native.GetSystemMetricsForDpi(smallIconWidth, dpi == 0 ? 96 : dpi);
        }
    }

    /// <summary>0xAARRGGBB: the text colours the taskbar uses for its own icons, the theme's own one in high contrast.</summary>
    public static unsafe uint Color
    {
        get
        {
            const uint getHighContrast = 0x42, on = 1;
            const int windowText = 8;
            var contrast = new HighContrast { Size = (uint)sizeof(HighContrast) };
            if (Native.SystemParametersInfo(getHighContrast, contrast.Size, ref contrast, 0) && (contrast.Flags & on) != 0)
            {
                var c = Native.GetSysColor(windowText);
                return 0xFF000000 | (c & 0xFF) << 16 | (c & 0xFF00) | (c >> 16 & 0xFF);
            }
            // The taskbar follows the Windows mode, not the app mode.
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is 1 ? 0xE4000000 : 0xFFFFFFFF;
        }
    }

    /// <summary>The caller owns the icon. Without an icon font (a damaged Windows) it is the program's own picture.</summary>
    public static nint Create(TrayState state, int size, uint color)
    {
        const uint icon = 1, fromFile = 0x10;
        if (TrayGlyph.Draw(Symbol(state), size) is not { } levels)
            return Native.LoadImage(0, Path.Combine(AppContext.BaseDirectory, "Assets", "Somike.ico"), icon, size, size, fromFile);
        var bits = Bitmap(levels, size, color);
        return Native.CreateIconFromResourceEx(bits, (uint)bits.Length, 1, 0x00030000, size, size, 0);
    }

    /// <summary>The icon resource format: a header, rows of BGRA from the bottom up, and an empty mask.</summary>
    private static byte[] Bitmap(byte[] levels, int size, uint color)
    {
        const int header = 40;
        var bits = new byte[header + size * size * 4 + (size + 31) / 32 * 4 * size];
        using var writer = new BinaryWriter(new MemoryStream(bits));
        writer.Write(header); writer.Write(size); writer.Write(size * 2); writer.Write((ushort)1); writer.Write((ushort)32);
        writer.BaseStream.Position = header;
        byte r = (byte)(color >> 16), g = (byte)(color >> 8), b = (byte)color;
        var light = r * 299 + g * 587 + b * 114 >= 128_000;
        for (var y = size - 1; y >= 0; y--)
            for (var x = 0; x < size; x++)
            {
                var opacity = TrayGlyph.Opacity(levels[y * size + x], light) * (color >> 24) / 255;
                writer.Write(b); writer.Write(g); writer.Write(r); writer.Write((byte)opacity);
            }
        return bits;
    }
}
