using Somike.Engine;
using System.Linq;

namespace Somike.Tray;

/// <summary>What the tray icon, its tooltip and the flyout say about the engine.</summary>
internal readonly record struct Status(TrayState Icon, string Headline, string Tooltip)
{
    public static Status Of(EngineState s)
    {
        var app = s.Sources.FirstOrDefault(a => a.Id == s.SourceId)?.Name is { Length: > 0 } name ? name : "the app";
        var mic = MicName(s);
        if (!s.Injector.Installed) return Off("Not connected to a microphone");
        if (mic.Length == 0) return s.Live.On ? Problem("Microphone not found") : Off("Microphone not found");
        if (s.Live.On && s.MicMutedInWindows) return Problem("Microphone is muted in Windows");
        return s.Live.Phase switch
        {
            "live" => new(TrayState.Live, "On", $"Somike - {app} is playing into {mic}"),
            "waiting" => Problem(s.Live.Message is { Length: > 0 } m ? m : $"Waiting for {app}"),
            "error" => Problem(s.Live.Message is { Length: > 0 } m ? m : "Sound could not be sent"),
            _ => Off("Off"),
        };
        static Status Off(string text) => new(TrayState.Idle, text, "Somike - " + Lower(text));
        static Status Problem(string text) => new(TrayState.Waiting, text, "Somike - " + Lower(text));
        static string Lower(string text) => char.ToLowerInvariant(text[0]) + text[1..];
    }

    /// <summary>"Microphone (fifine Microphone)" is "fifine Microphone": the part Windows adds says nothing.</summary>
    public static string MicName(EngineState s)
    {
        var name = s.Mics.FirstOrDefault(m => m.Id == s.MicId)?.Name ?? "";
        var open = name.IndexOf(" (", System.StringComparison.Ordinal);
        return open > 0 && name.EndsWith(')') ? name[(open + 2)..^1] : name;
    }
}
