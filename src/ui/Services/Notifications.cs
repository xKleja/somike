using System;

namespace Somike.Services;

/// <summary>
/// Windows notifications, shown through the tray icon. Only for things that happen while no window is open; Windows
/// holds them back during games and do not disturb.
/// </summary>
internal static class Notifications
{
    /// <summary>Set by the tray; until then notifications are dropped.</summary>
    public static Action<string, string>? Presenter { get; set; }

    public static void Show(string title, string text) => Presenter?.Invoke(title, text);
}
