using System.Linq;
using Somike.Engine;

namespace Somike.Pages;

/// <summary>
/// What Home says about the engine state. The title always answers: what do others hear right now?
/// </summary>
public sealed record HomeView
{
    public bool Ready { get; init; }
    public bool Setup { get; init; }
    public AudioApp? App { get; init; }
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    /// <summary>The detail is a warning: people in a call would hear themselves.</summary>
    public bool Caution { get; init; }
    public bool On { get; init; }
    public bool Live { get; init; }
    public bool CanSwitch { get; init; }
    public double Gain { get; init; } = 1;
    public bool ReplaceVoice { get; init; }

    public static HomeView From(EngineState s)
    {
        var app = s.Sources.FirstOrDefault(a => a.Id == s.SourceId);
        var name = app is null ? "" : app.System ? "all system audio" : Short(app.Name);
        var phase = s.Live.On ? s.Live.Phase : "off";
        var blocked = s.Injector.EnhancementsOff;
        var voiceOnly = s.MicMutedInWindows ? "Others hear nothing" : "Others hear only your voice";
        var echo = app is { System: true } or { VoiceChat: true };

        var (title, detail) = phase switch
        {
            "live" when blocked => (voiceOnly, $"{Capital(name)} can't get through until the microphone is repaired."),
            "live" => (s.MuteMic || s.MicMutedInWindows ? $"Others hear {name}, not your voice" : $"Others hear {name} and your voice", LiveDetail(s, app, name)),
            "waiting" => ($"Waiting for {name}", $"Starts by itself once it runs. {voiceOnly} until then."),
            "error" => ("Reconnecting", $"{SetupText.Sentence(s.Live.Message)} {voiceOnly} until then.".TrimStart()),
            _ when app is null => (voiceOnly, "Choose an app below, then start."),
            _ when blocked => (voiceOnly, "Repair the microphone first, then start."),
            _ when echo => (voiceOnly, app!.System ? "If you start, people in a call will hear themselves." : $"If you start, people in a {name} call will hear themselves."),
            _ => (voiceOnly, s.MuteMic ? $"Start to replace your voice with {name}." : $"Start to add {name}."),
        };
        return new()
        {
            Ready = s.Sources.Count > 0 || s.View == "setup",
            Setup = s.View == "setup",
            App = app,
            Title = title,
            Detail = detail,
            Caution = echo && !blocked && phase is ("off" or "live"),
            On = s.Live.On,
            Live = phase == "live",
            CanSwitch = s.Live.On || (app is not null && s.Injector.Installed && !blocked && !s.Setup.Busy),
            Gain = s.Gain,
            ReplaceVoice = s.MuteMic,
        };
    }

    private static string LiveDetail(EngineState s, AudioApp? app, string name) => app switch
    {
        { System: true } => "People in a call will hear themselves.",
        { VoiceChat: true } => $"People in a {name} call will hear themselves.",
        _ when !s.Injector.MicInUse => "No app is using your microphone right now.",
        { Active: false } => $"{name} is quiet right now.",
        _ => $"Through {s.Mics.FirstOrDefault(m => m.Id == s.MicId)?.Name ?? "your microphone"}.",
    };

    // A long name must not push "and your voice" out of the title.
    private static string Short(string name) => name.Length <= 30 ? name : name[..28].TrimEnd() + "\u2026";

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];
}
