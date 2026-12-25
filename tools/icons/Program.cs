using System;
using System.IO;
using System.Linq;
using System.Windows.Media;

namespace Somike.Icons;

/// <summary>somike-icons [repository root]: rebuilds every icon file from the SVG sources beside this program.</summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
        var sources = Path.Combine(root, "tools", "icons");
        var assets = Path.Combine(root, "src", "ui", "Assets");
        var preview = Path.Combine(root, "build", "icons");

        int[] sizes = [16, 20, 24, 28, 32, 36, 40, 48, 56, 64];
        var tray = sizes.ToDictionary(s => s, s => new Svg(Path.Combine(sources, "tray", $"{s}.svg")));
        Coverage Tray(int size, string state)
        {
            var picture = new DrawingGroup();
            picture.Children.Add(tray[size].Draw(state switch { "live" => ["mic", "fill", "bars"], "waiting" => ["mic", "mark"], _ => ["mic"] }));
            // Windows dims the unused waves of its volume icon the same way.
            if (state == "idle") picture.Children.Add(new DrawingGroup { Opacity = 0.45, Children = { tray[size].Draw("bars") } });
            return Coverage.Of(picture, size);
        }
        foreach (var state in new[] { "Idle", "Live", "Waiting" })
            Ico.Save(Path.Combine(assets, $"Tray{state}.ico"), [.. sizes.Select(s => Ico.Tint(Tray(s, state.ToLowerInvariant())))]);

        int[] appSizes = [16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256];
        var app = appSizes.Select(size =>
        {
            var own = Path.Combine(sources, "app", $"{size}.svg");
            var svg = new Svg(File.Exists(own) ? own : Path.Combine(sources, "app", "256.svg"));
            return Ico.Render(svg.Draw(), svg.Size, size);
        }).ToArray();
        Ico.Save(Path.Combine(assets, "Somike.ico"), app);
        File.WriteAllBytes(Path.Combine(assets, "Somike.png"), Ico.Png(app[^1]));

        Sheet.Save(preview, Tray);
        Sheet.SaveApp(preview, app);
        Console.WriteLine($"Icons written to {assets}, comparison in {preview}");
    }
}

