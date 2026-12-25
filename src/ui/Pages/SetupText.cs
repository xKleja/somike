using System.Collections.Generic;
using System.Linq;
using Somike.Engine;

namespace Somike.Pages;

/// <summary>Sentences about setup and repair, shared by the setup screen and the repair dialog.</summary>
public static class SetupText
{
    public const string AntiCheat = "Some anti-cheat software may object to audio tools.";
    public const string DriverEffectTitle = "Your microphone has its own effect";
    public const string DriverEffectButton = "Set up after it";
    public const string DriverEffect = "Its driver already adds one, for example noise suppression, so nothing was changed. Somike can be set up after that effect and keep it working. This is still experimental.";

    /// <summary>Which apps notice that Windows restarts its sound.</summary>
    public static string Interrupted(Preflight? check)
    {
        if (check is null) return "Calls and games are interrupted while Windows restarts its sound.";
        var silent = check.Playing.Except(check.UsingMic).ToArray();
        if (check.UsingMic.Count > 0)
            return $"{Join(check.UsingMic)} {(check.UsingMic.Count == 1 ? "is" : "are")} using your microphone and will be interrupted."
                + (silent.Length > 0 ? $" {Join(silent)} will go silent too." : "");
        return silent.Length > 0 ? $"{Join(silent)} will go silent for a moment."
            : "Nothing is playing or using your microphone right now.";
    }

    /// <summary>What setup does to this microphone.</summary>
    public static string Permission(Preflight? check) => $"Somike adds an audio effect to this microphone. {Changes(check)}".TrimEnd();

    /// <summary>Windows settings of this microphone that setup changes, or "".</summary>
    public static string Changes(Preflight? check) => check switch
    {
        { EffectPack.Length: > 0 } => $"{check.EffectPack} will be switched off for this microphone. It would keep Somike from sending.",
        { EnhancementsOff: true } => "Windows audio enhancements will be switched on for this microphone. Somike needs them.",
        _ => "",
    };

    public static string Join(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        <= 3 => $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}",
        _ => $"{names[0]}, {names[1]} and {names.Count - 2} more apps",
    };

    public static string Sentence(string text) => text.Length == 0 || ".!?…".Contains(text[^1]) ? text : text + ".";
}
