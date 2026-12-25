using Somike.Engine;
using Somike.Services;

namespace Somike.Pages;

/// <summary>"Start with Windows" on the setup screen. Applied only once setup has worked. A demo never touches the real entry.</summary>
internal static class SetupAutostart
{
    private static bool wanted, listening;
    private static bool IsDemo => App.Current.Options.Demo is not null;

    /// <summary>Not if it is on already, or if the user switched Somike off under Startup apps: only they can undo that.</summary>
    public static bool CanOffer => IsDemo || (!Autostart.IsEnabled && !Autostart.IsBlockedByUser);

    /// <summary>Set when setup starts. The setup screen is often gone by the time the result arrives, so it is kept here.</summary>
    public static bool Wanted
    {
        set
        {
            wanted = value;
            if (listening) return;
            listening = true;
            App.Current.Engine.SetupFinished += OnFinished;
        }
    }

    private static void OnFinished(SetupResult result)
    {
        if (result.Action != "install") return;
        var apply = wanted && result.Outcome == "ok";
        wanted = false;
        if (apply && !IsDemo) Autostart.TrySet(true);
    }
}
