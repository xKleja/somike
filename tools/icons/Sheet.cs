using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Somike.Icons;

/// <summary>build/icons/compare.png and measure.md: our tray glyph beside the real Windows ones, pixel by pixel.</summary>
internal static class Sheet
{
    private const int Zoom = 8;
    private static readonly int[] Sizes = [16, 20, 24, 28, 32, 40, 48];
    private static readonly (string Name, char Glyph, bool Vertical, double At)[] Native =
        [("E720 microphone", '\uE720', true, 0.3), ("E767 volume", '\uE767', true, 0.5), ("E701 Wi-Fi", '\uE701', false, 0.5), ("E83F battery", '\uE83F', true, 0.5)];
    private static readonly Color Dark = Color.FromRgb(0x1C, 0x1C, 0x1C), Light = Color.FromRgb(0xEE, 0xF1, 0xF5);

    /// <summary>The colours Windows draws its own tray icons in.</summary>
    private static readonly Color DarkInk = Colors.White, LightInk = Color.FromRgb(0x1A, 0x1A, 0x1A);

    public static double IdleStrength(bool light) => light ? 0.60 : 0.45;

    /// <summary>WCAG contrast of ink at this strength on a background.</summary>
    private static double Contrast(Color back, Color ink, double strength)
    {
        double Mix(byte b, byte i) => (b + (i - b) * strength) / 255;
        double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        double Light(double r, double g, double b) => 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b) + 0.05;
        double one = Light(back.R / 255.0, back.G / 255.0, back.B / 255.0), two = Light(Mix(back.R, ink.R), Mix(back.G, ink.G), Mix(back.B, ink.B));
        return Math.Max(one, two) / Math.Min(one, two);
    }

    public static void Save(string folder, Func<int, string, Coverage> ours)
    {
        var rows = Sizes.Select(size => Native.Select(n => (n.Name, Image: Coverage.OfGlyph(n.Glyph, size), n.Vertical, n.At))
            .Concat(new[] { "idle", "idlelight", "waiting", "live", "problem", "live-solid", "live-bars" }.Select(s => (Name: $"Somike {s}", Image: ours(size, s), Vertical: true, At: 0.47))).ToArray()).ToArray();

        var table = new StringBuilder("| px | glyph | left | top | right | bottom | width | height | stroke px | stroke / em | ink | solid pixels |\n|---|---|---|---|---|---|---|---|---|---|---|---|\n");
        foreach (var row in rows)
            foreach (var g in row)
            {
                var ink = Ink.Of(g.Image);
                var stroke = Stroke(g.Image, g.Vertical, g.At);
                table.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"| {g.Image.Size} | {g.Name} | {ink.Left:0.0} | {ink.Top:0.0} | {ink.Right:0.0} | {ink.Bottom:0.0} | {ink.Width:0.0} | {ink.Height:0.0} | {(stroke > g.Image.Size * 0.15 ? "filled | " : $"{stroke:0.00} | 1/{g.Image.Size / stroke:0.0}")} | {ink.Weight / g.Image.Size / g.Image.Size:P1} | {Solid(g.Image):P0} |"));
            }
        table.AppendLine(string.Create(CultureInfo.InvariantCulture, $"\nContrast of the idle bars with the taskbar: dark {Contrast(Dark, DarkInk, IdleStrength(false)):0.0} : 1, light {Contrast(Light, LightInk, IdleStrength(true)):0.0} : 1"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "measure.md"), table.ToString());

        const int gap = 24, caption = 34;
        var columns = rows[0].Length;
        var width = gap + columns * (48 * Zoom + gap);
        var height = rows.Sum(r => (r[0].Image.Size * (Zoom + 1) + caption + gap * 2) * 2);
        var visual = new DrawingVisual();
        RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
        using (var dc = visual.RenderOpen())
        {
            var y = 0;
            foreach (var row in rows)
                foreach (var (back, fore) in new[] { (Dark, DarkInk), (Light, LightInk) })
                {
                    var size = row[0].Image.Size;
                    var band = size * (Zoom + 1) + caption + gap * 2;
                    dc.DrawRectangle(new SolidColorBrush(back), null, new Rect(0, y, width, band));
                    for (var i = 0; i < columns; i++)
                    {
                        var x = gap + i * (48 * Zoom + gap);
                        Paint(dc, row[i].Image, x, y + gap, Zoom, fore);
                        Paint(dc, row[i].Image, x, y + gap + size * Zoom + gap / 2, 1, fore);
                        var ink = Ink.Of(row[i].Image);
                        var text = string.Create(CultureInfo.InvariantCulture, $"{row[i].Name}, {size} px   {ink.Width:0.0} x {ink.Height:0.0}\nstroke {Stroke(row[i].Image, row[i].Vertical, row[i].At):0.00} px, top {ink.Top:0.0}, bottom {ink.Bottom:0.0}, solid {Solid(row[i].Image):P0}");
                        dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, new SolidColorBrush(fore), 1), new Point(x + size + 10, y + gap + size * Zoom + gap / 2));
                    }
                    y += band;
                }
        }
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        File.WriteAllBytes(Path.Combine(folder, "compare.png"), Ico.Png(target));
    }

    /// <summary>build/icons/app.png: every app icon size at 1x on dark, mid and light, and the small ones enlarged.</summary>
    public static void SaveApp(string folder, IReadOnlyList<BitmapSource> icons)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
        using (var dc = visual.RenderOpen())
        {
            Color[] backs = [Dark, Color.FromRgb(0x80, 0x80, 0x80), Light];
            for (var row = 0; row < backs.Length; row++)
            {
                dc.DrawRectangle(new SolidColorBrush(backs[row]), null, new Rect(0, row * 290, 1360, 290));
                double x = 16;
                foreach (var icon in icons) { dc.DrawImage(icon, new Rect(x, row * 290 + 16, icon.PixelWidth, icon.PixelWidth)); x += icon.PixelWidth + 16; }
            }
            double left = 16;
            dc.DrawRectangle(new SolidColorBrush(Dark), null, new Rect(0, 870, 1360, 420));
            foreach (var icon in icons.Take(6)) { dc.DrawImage(icon, new Rect(left, 890, icon.PixelWidth * 8, icon.PixelWidth * 8)); left += icon.PixelWidth * 8 + 16; }
        }
        var target = new RenderTargetBitmap(1360, 1290, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        File.WriteAllBytes(Path.Combine(folder, "app.png"), Ico.Png(target));
    }

    private static void Paint(DrawingContext dc, Coverage c, int left, int top, int zoom, Color color)
    {
        for (var y = 0; y < c.Size; y++)
            for (var x = 0; x < c.Size; x++)
                if (c[x, y] > 0) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(c[x, y], color.R, color.G, color.B)), null, new Rect(left + x * zoom, top + y * zoom, zoom, zoom));
    }

    /// <summary>Thickness of the first stroke met from the left (or top): its coverage summed across.</summary>
    private static double Stroke(Coverage c, bool vertical, double at)
    {
        var line = (int)(c.Size * at);
        double sum = 0;
        for (var i = 0; i < c.Size; i++)
        {
            var value = vertical ? c[i, line] : c[line, i];
            if (value > 0) sum += value / 255.0; else if (sum > 0) break;
        }
        return sum;
    }

    /// <summary>Share of the inked pixels that are fully on: how crisp the drawing is.</summary>
    private static double Solid(Coverage c)
    {
        int on = 0, any = 0;
        for (var y = 0; y < c.Size; y++) for (var x = 0; x < c.Size; x++) { if (c[x, y] > 8) any++; if (c[x, y] > 247) on++; }
        return on / (double)any;
    }
}

