using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Somike.Services;

/// <summary>Development: pictures of the interface with demo data.</summary>
internal static class Screenshot
{
    /// <summary>
    /// What --dialog name opens. A page registers its dialogs in its constructor:
    /// Screenshot.Dialogs["uninstall"] = () => ShowUninstallDialog();
    /// </summary>
    public static Dictionary<string, Action> Dialogs { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mica and acrylic are not part of a rendered picture; this stands in for them.</summary>
    public static Brush Backdrop(ElementTheme theme) =>
        new SolidColorBrush(theme == ElementTheme.Light ? Windows.UI.Color.FromArgb(255, 243, 243, 243) : Windows.UI.Color.FromArgb(255, 32, 32, 32));

    /// <summary>
    /// Enlarges text like the Windows text size setting (100 to 225). Windows offers no per-app switch, so this applies
    /// the XAML formula to the text blocks that exist now; call it after the page has loaded.
    /// </summary>
    public static void ScaleText(DependencyObject parent, int percent)
    {
        if (percent <= 100) return;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FontIcon) continue;
            if (child is TextBlock { IsTextScaleFactorEnabled: true } text)
            {
                var size = text.FontSize;
                text.FontSize = size + Math.Max(0, 18 - Math.E * Math.Log(size)) * (percent / 100.0 - 1);
                if (text.LineHeight > 0) text.LineHeight *= text.FontSize / size;
            }
            ScaleText(child, percent);
        }
    }

    /// <summary>Renders the element and everything open above it to a PNG. The window may be off screen, but it must be shown.</summary>
    public static async Task SaveAsync(UIElement element, string path)
    {
        var (width, height, pixels) = await RenderAsync(element);
        var scale = element.XamlRoot.RasterizationScale;
        // The list starts with the topmost popup.
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(element.XamlRoot).Reverse())
        {
            if (popup.Child is not { } child || child.ActualSize.X < 1) continue;
            var at = child.TransformToVisual(element).TransformPoint(default);
            Blend(pixels, width, height, await RenderAsync(child), (int)Math.Round(at.X * scale), (int)Math.Round(at.Y * scale));
        }
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)width, (uint)height, scale * 96, scale * 96, pixels);
        await encoder.FlushAsync();
        var bytes = new byte[stream.Size];
        await stream.AsStreamForRead().ReadExactlyAsync(bytes);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllBytesAsync(path, bytes);
    }

    private static async Task<(int Width, int Height, byte[] Pixels)> RenderAsync(UIElement element)
    {
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(element);
        return (bitmap.PixelWidth, bitmap.PixelHeight, (await bitmap.GetPixelsAsync()).ToArray());
    }

    private static void Blend(byte[] target, int width, int height, (int Width, int Height, byte[] Pixels) layer, int left, int top)
    {
        for (var y = Math.Max(0, -top); y < layer.Height && y + top < height; y++)
            for (var x = Math.Max(0, -left); x < layer.Width && x + left < width; x++)
            {
                int from = (y * layer.Width + x) * 4, to = ((y + top) * width + x + left) * 4, rest = 255 - layer.Pixels[from + 3];
                for (var c = 0; c < 4; c++) target[to + c] = (byte)Math.Min(255, layer.Pixels[from + c] + target[to + c] * rest / 255);
            }
    }
}
