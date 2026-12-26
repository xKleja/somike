using System.Linq;
using Somike.Engine;
using Somike.Services;

namespace Somike.Tray;

/// <summary>Which icon and tooltip the engine state gets. The sentences are those of Home.</summary>
internal readonly record struct Status(TrayState Icon, string Tooltip)
{
    public static Status Of(EngineState s)
    {
        // The engine has not spoken yet.
        if (s.Sources.Count == 0 && s.View != "setup") return new(TrayState.Idle, "Somike");
        if (!s.Injector.Installed) return new(TrayState.Idle, "Somike is not set up on this microphone yet");
        return new(IconOf(s), "Somike - " + StatusText.Title(s));
    }

    private static TrayState IconOf(EngineState s)
    {
        if (!s.Live.On) return TrayState.Idle;
        // Something the user has to look at. Waiting for an app is normal, and so is a mute in the device: the app still
        // gets through. A mute in Windows may silence the app too.
        if (s.Live.Phase == "error" || (s.MicMutedInWindows && !s.MicMuteInDevice) || StatusText.Blocked(s) || s.Mics.All(m => m.Id != s.MicId)) return TrayState.Problem;
        return s.Live.Phase == "live" ? TrayState.Live : TrayState.Waiting;
    }
}
