using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Somike.Tray;

namespace Somike.Icons;

/// <summary>How much of each pixel a symbol covers, 0 to 16.</summary>
internal sealed class Coverage(int size, byte[] levels)
{
    public int Size => size;
    public byte this[int x, int y] => levels[y * size + x];
    public byte[] Levels => levels;

    /// <summary>What Somike puts on the taskbar.</summary>
    public static Coverage Of(char symbol, int size) => new(size, TrayGlyph.Draw(symbol, size) ?? throw new InvalidOperationException("No icon font"));

    /// <summary>The same symbol from its outline, filled by WPF with 16 x 16 samples: a check by another renderer.</summary>
    public static double[] OfOutline(char symbol, int size)
    {
        const int samples = 16;
        var big = size * samples;
        var text = new FormattedText(symbol.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe Fluent Icons"), size, Brushes.Black, 1);
        var visual = new DrawingVisual();
        RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(samples, samples));
            dc.DrawGeometry(Brushes.Black, null, text.BuildGeometry(new Point(0, (size - text.Height) / 2)));
        }
        var target = new RenderTargetBitmap(big, big, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var raw = new byte[big * big * 4];
        target.CopyPixels(raw, big * 4, 0);
        var sums = new double[size * size];
        for (var y = 0; y < big; y++)
            for (var x = 0; x < big; x++) sums[y / samples * size + x / samples] += raw[(y * big + x) * 4 + 3] / 255.0 / (samples * samples);
        return sums;
    }
}

/// <summary>Sub-pixel measurements of a symbol.</summary>
internal readonly record struct Ink(double Left, double Top, double Right, double Bottom, double Weight)
{
    public static Ink Of(Coverage c)
    {
        // Edges: the peak coverage of the outermost row or column says how far the ink reaches into it.
        double Edge(Func<int, int, byte> line, bool reverse)
        {
            for (var i = 0; i < c.Size; i++)
            {
                var row = reverse ? c.Size - 1 - i : i;
                double peak = 0;
                for (var j = 0; j < c.Size; j++) peak = Math.Max(peak, line(row, j) / 16.0);
                if (peak > 0) return reverse ? row + peak : row + 1 - peak;
            }
            return 0;
        }
        double sum = 0;
        foreach (var level in c.Levels) sum += level / 16.0;
        return new(Edge((x, y) => c[x, y], false), Edge((y, x) => c[x, y], false), Edge((x, y) => c[x, y], true), Edge((y, x) => c[x, y], true), sum / c.Levels.Length);
    }
}
