using System;
using System.Globalization;

namespace Somike.Services;

/// <summary>
/// Command line. For users: --tray (start hidden), --live. For development: --demo [scenario],
/// --screenshot file.png with --page, --theme light|dark, --width, --height.
/// </summary>
public sealed record LaunchOptions
{
    public bool Tray { get; init; }
    public bool Live { get; init; }
    public string? Demo { get; init; }
    public string? Screenshot { get; init; }
    public string Page { get; init; } = "home";
    public string? Theme { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    public static LaunchOptions Parse(string[] args)
    {
        var o = new LaunchOptions();
        for (var i = 0; i < args.Length; i++)
        {
            string? Value() => i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : null;
            int Number() => int.TryParse(Value(), CultureInfo.InvariantCulture, out var n) ? n : 0;
            o = args[i] switch
            {
                "--tray" => o with { Tray = true },
                "--live" => o with { Live = true },
                "--demo" => o with { Demo = Value() ?? "main" },
                "--screenshot" => o with { Screenshot = Value() },
                "--page" => o with { Page = Value() ?? "home" },
                "--theme" => o with { Theme = Value() },
                "--width" => o with { Width = Number() },
                "--height" => o with { Height = Number() },
                _ => o,
            };
        }
        // Screenshots always use demo data: never the user's devices or apps.
        return o.Screenshot is not null && o.Demo is null ? o with { Demo = "main" } : o;
    }
}
