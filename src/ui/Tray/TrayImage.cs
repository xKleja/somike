using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace Somike.Tray;

internal enum TrayState { Idle, Waiting, Live, Problem }

/// <summary>
/// Turns the white icons in Assets into an HICON of the exact size and colour the taskbar needs. Each size in the
/// files is drawn by hand (tools/icons), so nothing is scaled at the usual display scales.
/// </summary>
internal static class TrayImage
{
    private static readonly Dictionary<string, byte[]> Files = [];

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

    /// <summary>0xBBGGRR: the white or near black of the Windows icons, the theme's own text colour in high contrast.</summary>
    public static unsafe uint Color
    {
        get
        {
            const uint getHighContrast = 0x42, on = 1;
            const int windowText = 8;
            var contrast = new HighContrast { Size = (uint)sizeof(HighContrast) };
            if (Native.SystemParametersInfo(getHighContrast, contrast.Size, ref contrast, 0) && (contrast.Flags & on) != 0) return Native.GetSysColor(windowText);
            // The taskbar follows the Windows mode, not the app mode.
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is 1 ? 0x1A1A1Au : 0xFFFFFFu;
        }
    }

    /// <summary>The caller owns the icon.</summary>
    public static nint Create(TrayState state, int size, uint color)
    {
        // Dimmed bars need more strength in dark ink on a light taskbar.
        var dark = (color & 0xFF) * 299 + (color >> 8 & 0xFF) * 587 + (color >> 16 & 0xFF) * 114 < 128_000;
        var name = state == TrayState.Idle && dark ? "TrayIdleLight.ico" : $"Tray{state}.ico";
        if (!Files.TryGetValue(name, out var file)) Files[name] = file = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", name));
        var (side, bits) = Find(file, size);
        const int header = 40;
        for (var i = 0; i < side * side; i++)
        {
            bits[header + i * 4] = (byte)(color >> 16);
            bits[header + i * 4 + 1] = (byte)(color >> 8);
            bits[header + i * 4 + 2] = (byte)color;
        }
        return Native.CreateIconFromResourceEx(bits, (uint)bits.Length, 1, 0x00030000, size, size, 0);
    }

    /// <summary>The image of this size, or the next larger one at an unusual display scale.</summary>
    private static (int Side, byte[] Bits) Find(byte[] file, int size)
    {
        var count = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(4));
        var best = 0;
        for (var i = 0; i < count; i++)
        {
            best = i;
            if (file[6 + 16 * i] >= size) break;
        }
        var entry = file.AsSpan(6 + 16 * best, 16);
        var length = BinaryPrimitives.ReadInt32LittleEndian(entry[8..]);
        return (entry[0], file.AsSpan(BinaryPrimitives.ReadInt32LittleEndian(entry[12..]), length).ToArray());
    }
}
