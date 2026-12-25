using System;
using System.IO;
using System.Linq;

namespace Somike.Icons;

/// <summary>somike-icons [repository root]: rebuilds the app icon from tools/icons/app and draws the comparison sheets.</summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
        var sources = Path.Combine(root, "tools", "icons", "app");
        var assets = Path.Combine(root, "src", "ui", "Assets");
        var preview = Path.Combine(root, "build", "icons");

        int[] sizes = [16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256];
        var app = sizes.Select(size =>
        {
            // Small sizes have a drawing of their own; the others share the large one.
            var own = Path.Combine(sources, $"{size}.svg");
            var svg = new Svg(File.Exists(own) ? own : Path.Combine(sources, "256.svg"));
            return Ico.Render(svg.Draw(), svg.Size, size);
        }).ToArray();
        Ico.Save(Path.Combine(assets, "Somike.ico"), app);
        File.WriteAllBytes(Path.Combine(assets, "Somike.png"), Ico.Png(app[^1]));

        Sheet.Save(preview);
        Sheet.SaveApp(preview, app);
        Console.WriteLine($"App icon written to {assets}, sheets to {preview}");
    }
}
