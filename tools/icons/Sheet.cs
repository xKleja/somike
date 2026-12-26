using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Somike.Tray;

namespace Somike.Icons;

/// <summary>Pictures to judge the icons by: build/icons/compare.png with measure.md for the tray, app.png for the app icon.</summary>
internal static class Sheet
{
    private const int Zoom = 8;
    private static readonly int[] Sizes = [16, 20, 24, 28, 32, 36, 40, 48, 56, 64];
    private static readonly (string Name, char Symbol)[] Symbols =
    [
        ("Volume E767", '\uE767'), ("Wi-Fi E701", '\uE701'), ("Battery E83F", '\uE83F'),
        ("Not sending: Microphone E720", '\uE720'), ("Waiting: MicSleep EC55", '\uEC55'), ("Sending: MicOn EC71", '\uEC71'), ("Problem: MicError EC56", '\uEC56'),
    ];

    // The taskbar colours and the text colours Windows uses on them.
    private static readonly Color Dark = Color.FromRgb(0x1C, 0x1C, 0x1C), Light = Color.FromRgb(0xEE, 0xF1, 0xF5);

    public static void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        var table = new StringBuilder("| px | symbol | left | top | right | bottom | ink | difference from its outline |\n|---|---|---|---|---|---|---|---|\n");
        foreach (var size in Sizes)
            foreach (var (name, symbol) in Symbols)
            {
                var c = Coverage.Of(symbol, size);
                var ink = Ink.Of(c);
                var difference = Coverage.OfOutline(symbol, size).Zip(c.Levels, (a, b) => Math.Abs(a - b / 16.0)).Average();
                table.AppendLine(string.Create(CultureInfo.InvariantCulture, $"| {size} | {name} | {ink.Left:0.0} | {ink.Top:0.0} | {ink.Right:0.0} | {ink.Bottom:0.0} | {ink.Weight:P1} | {difference:P2} |"));
            }
        table.AppendLine("\nPixels that differ between two states, of those that either one uses (16 px / 28 px):\n");
        var states = Symbols[3..];
        for (var i = 0; i < states.Length; i++)
            for (var j = i + 1; j < states.Length; j++)
                table.AppendLine(string.Create(CultureInfo.InvariantCulture, $"- {states[i].Name} / {states[j].Name}: {Apart(states[i].Symbol, states[j].Symbol, 16):P0} / {Apart(states[i].Symbol, states[j].Symbol, 28):P0}"));
        File.WriteAllText(Path.Combine(folder, "measure.md"), table.ToString());

        const int gap = 24, caption = 30;
        int[] shown = [16, 20, 24, 28, 32, 40, 48];
        var width = gap + Symbols.Length * (48 * Zoom + gap);
        var height = shown.Sum(size => (size * (Zoom + 1) + caption + gap * 2) * 2);
        var visual = new DrawingVisual();
        RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
        using (var dc = visual.RenderOpen())
        {
            var y = 0;
            foreach (var size in shown)
                foreach (var dark in new[] { true, false })
                {
                    var band = size * (Zoom + 1) + caption + gap * 2;
                    dc.DrawRectangle(new SolidColorBrush(dark ? Dark : Light), null, new Rect(0, y, width, band));
                    for (var i = 0; i < Symbols.Length; i++)
                    {
                        var x = gap + i * (48 * Zoom + gap);
                        var c = Coverage.Of(Symbols[i].Symbol, size);
                        Paint(dc, c, x, y + gap, Zoom, dark);
                        Paint(dc, c, x, y + gap + size * Zoom + gap / 2, 1, dark);
                        var text = string.Create(CultureInfo.InvariantCulture, $"{Symbols[i].Name}, {size} px, ink {Ink.Of(c).Weight:P1}");
                        dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, dark ? Brushes.White : Brushes.Black, 1), new Point(x + size + 10, y + gap + size * Zoom + gap / 2));
                    }
                    y += band;
                }
        }
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        File.WriteAllBytes(Path.Combine(folder, "compare.png"), Ico.Png(target));
    }

    /// <summary>Share of the used pixels that change by more than a quarter.</summary>
    private static double Apart(char one, char two, int size)
    {
        var pairs = Coverage.Of(one, size).Levels.Zip(Coverage.Of(two, size).Levels).Where(p => p.First + p.Second > 0).ToArray();
        return pairs.Count(p => Math.Abs(p.First - p.Second) > 4) / (double)pairs.Length;
    }

    private static void Paint(DrawingContext dc, Coverage c, int left, int top, int zoom, bool dark)
    {
        for (var y = 0; y < c.Size; y++)
            for (var x = 0; x < c.Size; x++)
            {
                var opacity = TrayGlyph.Opacity(c[x, y], dark);
                if (opacity == 0) continue;
                var color = dark ? Color.FromArgb(opacity, 255, 255, 255) : Color.FromArgb((byte)(opacity * 0xE4 / 255), 0, 0, 0);
                dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(left + x * zoom, top + y * zoom, zoom, zoom));
            }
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
}
