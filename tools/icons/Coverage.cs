using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Somike.Icons;

/// <summary>One 8-bit coverage image: how much of each pixel the shape covers.</summary>
internal sealed class Coverage(int size, byte[] pixels)
{
    // 16 x 16 samples per pixel: 257 levels, so the result does not depend on a renderer's antialiasing.
    private const int Samples = 16;

    public int Size => size;
    public byte this[int x, int y] => pixels[y * size + x];

    /// <summary>Rasterises a drawing whose canvas is size x size.</summary>
    public static Coverage Of(Drawing drawing, int size)
    {
        var big = size * Samples;
        var visual = new DrawingVisual();
        RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(Samples, Samples));
            dc.DrawDrawing(drawing);
        }
        var target = new RenderTargetBitmap(big, big, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var raw = new byte[big * big * 4];
        target.CopyPixels(raw, big * 4, 0);
        var sums = new int[size * size];
        for (var y = 0; y < big; y++)
            for (var x = 0; x < big; x++) sums[y / Samples * size + x / Samples] += raw[(y * big + x) * 4 + 3];
        return new Coverage(size, Array.ConvertAll(sums, s => (byte)Math.Round(s / (double)(Samples * Samples))));
    }

    /// <summary>A Segoe Fluent Icons glyph on its em square, which is how the taskbar lays its own icons out.</summary>
    public static Coverage OfGlyph(char glyph, int size)
    {
        var text = new FormattedText(glyph.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe Fluent Icons"), size, Brushes.Black, 1);
        return Of(new GeometryDrawing(Brushes.Black, null, text.BuildGeometry(new Point(0, (size - text.Height) / 2))), size);
    }
}

/// <summary>Sub-pixel measurements of a coverage image.</summary>
internal readonly record struct Ink(double Left, double Top, double Right, double Bottom, double Weight)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;

    public static Ink Of(Coverage c)
    {
        // Edges: the peak coverage of the outermost row or column says how far the ink reaches into it.
        double Peak(Func<int, byte> at) { double m = 0; for (var i = 0; i < c.Size; i++) m = Math.Max(m, at(i)); return m / 255; }
        double Edge(Func<int, int, byte> line, bool reverse)
        {
            for (var i = 0; i < c.Size; i++)
            {
                var row = reverse ? c.Size - 1 - i : i;
                var peak = Peak(j => line(row, j));
                if (peak > 0.04) return reverse ? row + peak : row + 1 - peak;
            }
            return 0;
        }
        double sum = 0;
        for (var y = 0; y < c.Size; y++) for (var x = 0; x < c.Size; x++) sum += c[x, y] / 255.0;
        return new(Edge((x, y) => c[x, y], false), Edge((y, x) => c[x, y], false),
                   Edge((x, y) => c[x, y], true), Edge((y, x) => c[x, y], true), sum);
    }
}
