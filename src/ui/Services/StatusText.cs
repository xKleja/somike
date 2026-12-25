using System;
using System.Linq;
using Somike.Engine;

namespace Somike.Services;

/// <summary>
/// What others hear right now, in one sentence, and one line of news below it. The same words on Home and in the
/// flyout. No Windows calls here.
/// </summary>
internal static class StatusText
{
    private const int LongestName = 28;

    public static string Title(EngineState state) => Title(state, LongestName);

    /// <summary>For little space: only the name of the app is shortened, so "and your voice" always stays readable.</summary>
    public static string Title(EngineState state, int longestName)
    {
        if (state.Mics.Count == 0) return "No microphone found";
        if (state.View == "setup") return "Somike is not set up on this microphone";
        var name = Name(state, longestName);
        return Phase(state) switch
        {
            "live" when Blocked(state) => WithoutApp(state),
            "live" when MuteMayHideApp(state) => "Your microphone is muted in Windows",
            "live" => state.MuteMic || state.MicMutedInWindows ? $"Others hear {name}, not your voice" : $"Others hear {name} and your voice",
            "waiting" => $"Waiting for {name}",
            "error" => "Reconnecting",
            _ => WithoutApp(state),
        };
    }

    /// <summary>The usual detail while sending: a new user does not know where others hear it.</summary>
    public const string Everywhere = "In every call and game that uses this microphone.";
    /// <summary>Next to the switch "Send my voice too". Somike can't see whether a call or a game is muted.</summary>
    public const string HowToMute = "To mute only yourself, switch this off. Muting in the call or game also mutes the app.";

    /// <summary>One line below the title. "" only when there is no microphone set up: the line never comes and goes.</summary>
    public static string Detail(EngineState state)
    {
        if (state.Mics.Count == 0) return "Plug one in and it appears here.";
        if (state.View == "setup") return "";
        var app = App(state);
        var name = Name(state, LongestName);
        var blocked = Blocked(state);
        return Phase(state) switch
        {
            "live" when state.Injector.EnhancementsOff => $"{Capital(name)} can't be sent until the microphone is repaired.",
            "live" when blocked => $"{Capital(name)} can't get through right now.",
            "live" when MuteMayHideApp(state) => state.MuteMic ? "Others may not hear the app either. Unmute it in Windows."
                : "Others may not hear the app either. Unmute it and switch off \"Send my voice too\" instead.",
            "live" when HearsItself(state) => $"{Callers(app, name)} will hear themselves.",
            "live" when !state.Injector.MicInUse => "No app is using your microphone right now.",
            "live" when app is { Active: false } => $"{name} is quiet right now.",
            "live" => Everywhere,
            "waiting" => $"Sending starts when it opens. {WithoutApp(state)} until then.",
            "error" => $"{News(state.Live.Message)} {WithoutApp(state)} until then.".TrimStart(),
            _ when app is null => "Choose an app, then start.",
            _ when state.Injector.EnhancementsOff => "Repair the microphone first, then start.",
            _ when state.MicMutedInWindows => state.MicMuteInDevice ? $"Your microphone is muted in Windows. Start to send only {name}."
                : "Your microphone is muted in Windows. Unmute it, then start.",
            _ when HearsItself(state) => $"If you start, {Callers(app, name, "people")} will hear themselves.",
            _ => state.MuteMic ? $"Start to send {name} instead of your voice." : $"Start to send {name} to your microphone.",
        };
    }

    /// <summary>The chosen sound contains the voices of a call: they would come back to the people in it.</summary>
    public static bool HearsItself(EngineState state) => App(state) is { System: true } or { VoiceChat: true };

    /// <summary>A mute that Windows does in software may also silence what Somike sends. One in the device does not.</summary>
    private static bool MuteMayHideApp(EngineState state) => state.MicMutedInWindows && !state.MicMuteInDevice;

    /// <summary>Set up, but nothing reaches the microphone now.</summary>
    public static bool Blocked(EngineState state) => state.Injector.EnhancementsOff || state.Injector.NotRunning;
    private static string Phase(EngineState state) => state.Live.On ? state.Live.Phase : "off";
    private static AudioApp? App(EngineState state) => state.Sources.FirstOrDefault(a => a.Id == state.SourceId);
    private static string WithoutApp(EngineState state) => state.MicMutedInWindows ? "Others hear nothing" : "Others hear only your voice";
    private static string Callers(AudioApp? app, string name, string people = "People") => app is { System: true } ? $"{people} in a call" : $"{people} in a {name} call";
    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static string Name(EngineState state, int longest) => App(state) switch
    {
        null => "the app",
        { System: true } => "all system audio",
        { Name: var name } => name.Length <= Math.Max(longest, 2) ? name : name[..(Math.Max(longest, 2) - 1)].TrimEnd() + "\u2026",
    };

    /// <summary>"Audio changed, reconnecting" under the title "Reconnecting" is "Audio changed."</summary>
    private static string News(string message)
    {
        foreach (var known in (string[])[", reconnecting", ", retrying"])
            if (message.EndsWith(known, StringComparison.OrdinalIgnoreCase)) message = message[..^known.Length];
        return message.Length == 0 || ".!?\u2026".Contains(message[^1]) ? message : message + ".";
    }
}
