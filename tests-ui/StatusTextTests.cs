using Microsoft.VisualStudio.TestTools.UnitTesting;
using Somike.Engine;
using Somike.Services;

namespace Somike.Tests;

[TestClass]
public class StatusTextTests
{
    private static readonly EngineState Base = new()
    {
        Mics = [new("m", "Microphone")],
        MicId = "m",
        Injector = new(true, MicInUse: true),
        Sources =
        [
            new("spotify.exe", "Spotify", Running: true, Active: true),
            new("vlc.exe", "VLC"),
            new("discord.exe", "Discord", Running: true, Active: true, VoiceChat: true),
            new("long.exe", "Microsoft Visual Studio Installer Projects", Running: true, Active: true),
            new("system", "All system audio", Running: true, Active: true, System: true),
        ],
        SourceId = "spotify.exe",
    };
    private static readonly EngineState Live = Base with { Live = new(true, "live") };

    private static void Says(EngineState state, string title, string detail)
    {
        Assert.AreEqual(title, StatusText.Title(state));
        Assert.AreEqual(detail, StatusText.Detail(state));
    }

    [TestMethod]
    public void Off()
    {
        Says(Base, "Others hear only your voice", "Start to send Spotify to your microphone.");
        Says(Base with { MuteMic = true }, "Others hear only your voice", "Start to send Spotify instead of your voice.");
        Says(Base with { SourceId = "" }, "Others hear only your voice", "Choose an app, then start.");
        Says(Base with { MicMutedInWindows = true }, "Others hear nothing", "Your microphone is muted in Windows. Unmute it, then start.");
        Says(Base with { MicMutedInWindows = true, MicMuteInDevice = true }, "Others hear nothing", "Your microphone is muted in Windows. Start to send only Spotify.");
        Says(Base with { SourceId = "discord.exe" }, "Others hear only your voice", "If you start, people in a Discord call will hear themselves.");
        Says(Base with { Injector = new(true, EnhancementsOff: true) }, "Others hear only your voice", "Repair the microphone first, then start.");
    }

    [TestMethod]
    public void Sending()
    {
        Says(Live, "Others hear Spotify and your voice", StatusText.Everywhere);
        Says(Live with { MuteMic = true }, "Others hear Spotify, not your voice", StatusText.Everywhere);
        Says(Live with { MicMutedInWindows = true, MicMuteInDevice = true }, "Others hear Spotify, not your voice", StatusText.Everywhere);
        Says(Live with { MicMutedInWindows = true }, "Your microphone is muted in Windows", "Others may not hear the app either. Unmute it and switch off \"Send my voice too\" instead.");
        Says(Live with { MicMutedInWindows = true, MuteMic = true }, "Your microphone is muted in Windows", "Others may not hear the app either. Unmute it in Windows.");
        Says(Live with { Injector = new(true, MicInUse: true, NotRunning: true) }, "Others hear only your voice", "Spotify can't get through right now.");
        Says(Live with { Injector = new(true) }, "Others hear Spotify and your voice", "No app is using your microphone right now.");
        Says(Live with { SourceId = "vlc.exe" }, "Others hear VLC and your voice", "VLC is quiet right now.");
        Says(Live with { SourceId = "discord.exe" }, "Others hear Discord and your voice", "People in a Discord call will hear themselves.");
        Says(Live with { SourceId = "system" }, "Others hear all system audio and your voice", "People in a call will hear themselves.");
        Says(Live with { SourceId = "system", Injector = new(true, EnhancementsOff: true) }, "Others hear only your voice", "All system audio can't be sent until the microphone is repaired.");
    }

    [TestMethod]
    public void NotYet()
    {
        Says(Base with { SourceId = "vlc.exe", Live = new(true, "waiting") }, "Waiting for VLC", "Sending starts when it opens. Others hear only your voice until then.");
        Says(Base with { Live = new(true, "error", "Audio changed, reconnecting") }, "Reconnecting", "Audio changed. Others hear only your voice until then.");
        Says(Base with { Live = new(true, "error") }, "Reconnecting", "Others hear only your voice until then.");
        Says(Base with { View = "setup" }, "Somike is not set up on this microphone", "");
        Says(new EngineState { View = "setup" }, "No microphone found", "Plug one in and it appears here.");
    }

    [TestMethod]
    public void OnlyTheNameGetsShorter()
    {
        var state = Live with { SourceId = "long.exe" };
        Assert.AreEqual("Others hear Microsoft Visual Studio Ins\u2026 and your voice", StatusText.Title(state));
        Assert.AreEqual("Others hear Microsoft\u2026 and your voice", StatusText.Title(state, 11));
        Assert.AreEqual("Others hear M\u2026 and your voice", StatusText.Title(state, 0));
    }
}
