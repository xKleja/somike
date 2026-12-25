using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Somike.Icons;

/// <summary>Writes .ico files: 32-bit bitmaps, PNG from 96 px up.</summary>
internal static class Ico
{
    /// <summary>White with the given coverage. The app tints it for the taskbar.</summary>
    public static BitmapSource Tint(Coverage c)
    {
        var bgra = new byte[c.Size * c.Size * 4];
        for (var i = 0; i < c.Size * c.Size; i++)
        {
            var a = c[i % c.Size, i / c.Size];
            if (a > 0) bgra[i * 4] = bgra[i * 4 + 1] = bgra[i * 4 + 2] = 255;
            bgra[i * 4 + 3] = a;
        }
        return BitmapSource.Create(c.Size, c.Size, 96, 96, PixelFormats.Bgra32, null, bgra, c.Size * 4);
    }

    /// <summary>A coloured drawing, antialiased with 8 x 8 samples per pixel.</summary>
    public static BitmapSource Render(Drawing drawing, double canvas, int size)
    {
        const int n = 8;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size * n / canvas, size * n / canvas));
            dc.DrawDrawing(drawing);
        }
        var big = new RenderTargetBitmap(size * n, size * n, 96, 96, PixelFormats.Pbgra32);
        big.Render(visual);
        var raw = new byte[size * n * size * n * 4];
        big.CopyPixels(raw, size * n * 4, 0);
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                for (var c = 0; c < 4; c++)
                {
                    var sum = 0;
                    for (var j = 0; j < n; j++) for (var i = 0; i < n; i++) sum += raw[((y * n + j) * size * n + x * n + i) * 4 + c];
                    pixels[(y * size + x) * 4 + c] = (byte)Math.Round(sum / (double)(n * n));
                }
        return new FormatConvertedBitmap(BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4), PixelFormats.Bgra32, null, 0);
    }

    public static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public static void Save(string file, IReadOnlyList<BitmapSource> images)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var writer = new BinaryWriter(File.Create(file));
        writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)images.Count);
        var offset = 6 + 16 * images.Count;
        var blobs = new List<byte[]>();
        foreach (var image in images)
        {
            var blob = image.PixelWidth >= 96 ? Png(image) : Bitmap(image);
            blobs.Add(blob);
            var side = (byte)(image.PixelWidth & 255);
            writer.Write(side); writer.Write(side); writer.Write((ushort)0);
            writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(blob.Length); writer.Write(offset);
            offset += blob.Length;
        }
        foreach (var blob in blobs) writer.Write(blob);
    }

    /// <summary>BITMAPINFOHEADER, bottom-up BGRA rows, then the 1-bit mask that old code paths still read.</summary>
    private static byte[] Bitmap(BitmapSource image)
    {
        var size = image.PixelWidth;
        var pixels = new byte[size * size * 4];
        image.CopyPixels(pixels, size * 4, 0);
        var maskStride = (size + 31) / 32 * 4;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(40); writer.Write(size); writer.Write(size * 2); writer.Write((ushort)1); writer.Write((ushort)32);
        writer.Write(0); writer.Write(size * size * 4 + maskStride * size); writer.Write(0L); writer.Write(0L);
        for (var y = size - 1; y >= 0; y--) writer.Write(pixels, y * size * 4, size * 4);
        for (var y = size - 1; y >= 0; y--)
        {
            var row = new byte[maskStride];
            for (var x = 0; x < size; x++) if (pixels[(y * size + x) * 4 + 3] == 0) row[x / 8] |= (byte)(0x80 >> x % 8);
            writer.Write(row);
        }
        return stream.ToArray();
    }
}
