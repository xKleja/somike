using Microsoft.UI.Xaml.Controls;
using Somike.Engine;

namespace Somike.Pages;

public enum NoticeAction { None, Repair, UseDriverEffect, SoundSettings, MicPrivacy }

/// <summary>The one message a page shows about the microphone, with at most one way to fix it.</summary>
public sealed record SetupNotice(InfoBarSeverity Severity, string Title, string Message,
    NoticeAction Action = NoticeAction.None, string Button = "")
{
    /// <summary>The most important problem of the chosen microphone. <paramref name="last"/>: how the last repair ended.
    /// <paramref name="withMute"/>: false where the page says itself that Windows mutes the microphone.</summary>
    public static SetupNotice? For(EngineState s, SetupResult? last, bool withMute)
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
        // Also after a repair that worked: another audio service did not come back.
        if (last is { RestartPc: true })
            return new(InfoBarSeverity.Warning, "Restart the PC", SetupText.Sentence(last.Message.Length > 0 ? last.Message : "Windows needs it to finish the change"));
        if (s.Injector.EnhancementsOff)
            return new(InfoBarSeverity.Warning, "Windows switched off audio enhancements for this microphone",
                "Somike can't send anything until this is repaired.", NoticeAction.Repair, "Repair");
        if (s.Injector.NotRunning)
            return new(InfoBarSeverity.Warning, "Somike isn't running on this microphone",
                "Others can't hear the app. Either another app uses the microphone alone, or Windows Audio has to restart. Repair restarts it.", NoticeAction.Repair, "Repair");
        if (s.Injector.NeedsUpdate)
            return new(InfoBarSeverity.Warning, "Somike is out of date on this microphone",
                "Some calls and games may not hear the app until this is repaired.", NoticeAction.Repair, "Repair");
        if (s.Injector.EffectPack.Length > 0)
            return new(InfoBarSeverity.Warning, $"{s.Injector.EffectPack} is on for this microphone",
                "It may keep Somike from sending. Repairing switches it off.", NoticeAction.Repair, "Repair");
        if (s.MicMutedInWindows && withMute)
            return new(InfoBarSeverity.Warning, "Your microphone is muted in Windows",
                (s.MicMuteInDevice ? "" : "Others may not hear an app that you send either. ") + "To mute only yourself while sending, unmute it and switch off \"Send my voice too\" on Home.", NoticeAction.SoundSettings, "Sound settings");
        return null;
    }
}
