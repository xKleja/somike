using Microsoft.UI.Xaml.Controls;
using Somike.Engine;

namespace Somike.Pages;

public enum NoticeAction { None, Repair, UseDriverEffect, SoundSettings, MicPrivacy }

/// <summary>The one message a page shows about the microphone, with at most one way to fix it.</summary>
public sealed record SetupNotice(InfoBarSeverity Severity, string Title, string Message,
    NoticeAction Action = NoticeAction.None, string Button = "")
{
    /// <summary>The most important problem of the chosen microphone. <paramref name="last"/>: how the last repair ended.</summary>
    public static SetupNotice? For(EngineState s, SetupResult? last)
    {
        if (s.View == "setup") return null;
        if (s.Setup.Busy) return new(InfoBarSeverity.Informational, "Repairing Somike on this microphone", s.Setup.Message);
        if (last?.Outcome == "refused")
            return new(InfoBarSeverity.Warning, SetupText.DriverEffectTitle,
                SetupText.DriverEffect,
                NoticeAction.UseDriverEffect, SetupText.DriverEffectButton);
        if (last?.Outcome == "failed" || (last is null && s.Setup.Error))
            return new(InfoBarSeverity.Error, "The repair did not work",
                SetupText.Sentence(last?.Message is { Length: > 0 } text ? text : s.Setup.Message), NoticeAction.Repair, "Try again");
        if (s.Injector.EnhancementsOff)
            return new(InfoBarSeverity.Warning, "Windows switched off audio enhancements for this microphone",
                "Somike can't send anything until this is repaired.", NoticeAction.Repair, "Repair");
        if (s.Injector.NotRunning)
            return new(InfoBarSeverity.Warning, "Somike isn't running on this microphone yet",
                "Others can't hear the app. Windows Audio has to restart once: all sound pauses for a moment.", NoticeAction.Repair, "Repair");
        if (s.Injector.NeedsUpdate)
            return new(InfoBarSeverity.Warning, "Somike is out of date on this microphone",
                "Some calls and games may not hear the app until this is repaired.", NoticeAction.Repair, "Repair");
        if (s.Injector.EffectPack.Length > 0)
            return new(InfoBarSeverity.Warning, $"{s.Injector.EffectPack} is on for this microphone",
                "It may keep Somike from sending. Repairing switches it off.", NoticeAction.Repair, "Repair");
        if (s.MicMutedInWindows)
            return new(InfoBarSeverity.Warning, "Your microphone is muted in Windows",
                "Others can't hear your voice, and may not hear the app either.", NoticeAction.SoundSettings, "Sound settings");
        return null;
    }
}
