using System;
using System.Runtime.InteropServices;

namespace Somike.Tray;

/// <summary>
/// Draws a symbol from the icon font of Windows, the way the taskbar draws its own icons: the glyph is as large as the
/// icon and starts on a whole pixel. The font is part of Windows; nothing of it is stored in Somike.
/// </summary>
internal static unsafe partial class TrayGlyph
{
    // Windows 11, then Windows 10: both have these symbols at the same places.
    private static readonly string[] Fonts = ["Segoe Fluent Icons", "Segoe MDL2 Assets"];

    /// <summary>
    /// What the text renderer of Windows makes of 0 to 16 sixteenths, for light and for dark ink. It strengthens light text
    /// and thins dark text a little; without this our icon would look weaker than its neighbours. Measured with a FontIcon.
    /// </summary>
    private static readonly byte[] LightInk = [0, 31, 61, 87, 110, 130, 147, 163, 177, 188, 199, 209, 218, 227, 236, 245, 255],
        DarkInk = [0, 19, 34, 47, 60, 74, 88, 103, 118, 133, 150, 168, 184, 203, 220, 238, 255];

    public static byte Opacity(byte level, bool lightInk) => (lightInk ? LightInk : DarkInk)[Math.Min(level, (byte)16)];

    /// <summary>size x size values from 0 to 16: how much of each pixel the symbol covers, sampled 4 x 4 like DirectWrite. Null: no icon font.</summary>
    public static byte[]? Draw(char symbol, int size)
    {
        var dc = CreateCompatibleDC(0);
        try
        {
            foreach (var name in Fonts)
            {
                // A negative height is the size of the em square, which is the size of these symbols.
                var font = CreateFont(-size, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 4, 0, name);
                var before = SelectObject(dc, font);
                try
                {
                    if (FaceOf(dc) == name) return Draw(dc, symbol, size);
                }
                finally
                {
                    SelectObject(dc, before);
                    DeleteObject(font);
                }
            }
            return null;
        }
        finally { DeleteDC(dc); }
    }

    private static byte[]? Draw(nint dc, char symbol, int size)
    {
        const uint gray17 = 5, unhinted = 0x100, failed = 0xFFFFFFFF;
        var upright = new Matrix { M11 = 0x10000, M22 = 0x10000 };
        var length = GetGlyphOutline(dc, symbol, gray17 | unhinted, out var box, 0, null, upright);
        if (length is 0 or failed || GetTextMetrics(dc, out var text) == 0) return null;
        var levels = new byte[length];
        fixed (byte* target = levels) if (GetGlyphOutline(dc, symbol, gray17 | unhinted, out box, length, target, upright) == failed) return null;

        var result = new byte[size * size];
        int stride = (box.Width + 3) & ~3, left = box.X + (size - box.Advance) / 2, top = text.Ascent - box.Y + (size - text.Height) / 2;
        for (var y = Math.Max(0, -top); y < box.Height && y + top < size; y++)
            for (var x = Math.Max(0, -left); x < box.Width && x + left < size; x++)
                result[(y + top) * size + x + left] = levels[y * stride + x];
        return result;
    }

    private static string FaceOf(nint dc)
    {
        var name = stackalloc char[64];
        return GetTextFace(dc, 64, name) > 0 ? new string(name) : "";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Matrix { public int M11, M12, M21, M22; }

    [StructLayout(LayoutKind.Sequential)]
    private struct GlyphBox { public int Width, Height, X, Y; public short Advance, AdvanceY; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TextMetrics
    {
        public int Height, Ascent, Descent, InternalLeading, ExternalLeading, AverageWidth, MaximumWidth, Weight, Overhang, AspectX, AspectY;
        public ushort First, Last, Default, Break;
        public byte Italic, Underlined, StruckOut, PitchAndFamily, CharSet;
    }

    [LibraryImport("gdi32")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32")] private static partial int DeleteDC(nint dc);
    [LibraryImport("gdi32", EntryPoint = "CreateFontW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFont(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut, uint charSet, uint outPrecision, uint clipPrecision, uint quality, uint pitch, string face);
    [LibraryImport("gdi32")] private static partial nint SelectObject(nint dc, nint item);
    [LibraryImport("gdi32")] private static partial int DeleteObject(nint item);
    [LibraryImport("gdi32", EntryPoint = "GetTextFaceW")] private static partial int GetTextFace(nint dc, int capacity, char* name);
    [LibraryImport("gdi32", EntryPoint = "GetTextMetricsW")] private static partial int GetTextMetrics(nint dc, out TextMetrics metrics);
    [LibraryImport("gdi32", EntryPoint = "GetGlyphOutlineW")] private static partial uint GetGlyphOutline(nint dc, uint character, uint format, out GlyphBox box, uint capacity, byte* bits, in Matrix matrix);
}
