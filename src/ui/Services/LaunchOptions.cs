using System;
using System.Globalization;

namespace Somike.Services;

/// <summary>
/// Command line. For users: --tray (start hidden), --live (start playing), --exit (quit the running Somike and wait
/// until it is gone). For development: --demo [scenario], --hidden (nothing on the desktop or taskbar),
/// --tray-check file (adds the icon for a moment and writes what Windows says), --screenshot file.png with
/// --page home|mic|soundboard|settings|flyout, --dialog name (message, error, or what a page registers), --theme light|dark, --width and --height in
/// effective pixels, --text-scale 100-225.
/// </summary>
public sealed record LaunchOptions
{
    public bool Tray { get; init; }
    public bool Live { get; init; }
    public bool Exit { get; init; }
    public string? Demo { get; init; }
    public bool Hidden { get; init; }
    public string? TrayCheck { get; init; }
    public string? Screenshot { get; init; }
    public string Page { get; init; } = "home";
    public string? Dialog { get; init; }
    public string? Theme { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int TextScale { get; init; } = 100;

    /// <summary>A test run: no message boxes.</summary>
    public bool IsUnattended => Hidden || Screenshot is not null || TrayCheck is not null;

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
                "--exit" => o with { Exit = true },
                "--demo" => o with { Demo = Value() ?? "main" },
                "--hidden" => o with { Hidden = true },
                "--tray-check" => o with { TrayCheck = Value() },
                "--screenshot" => o with { Screenshot = Value() },
                "--page" => o with { Page = Value() ?? "home" },
                "--dialog" => o with { Dialog = Value() },
                "--theme" => o with { Theme = Value() },
                "--width" => o with { Width = Number() },
                "--height" => o with { Height = Number() },
                "--text-scale" => o with { TextScale = Math.Clamp(Number(), 100, 225) },
                _ => o,
            };
        }
        // Test runs always use demo data: never the user's devices or apps.
        return o.IsUnattended && o.Demo is null ? o with { Demo = "main" } : o;
    }
}
