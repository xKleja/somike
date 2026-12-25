namespace Somike.Services;

/// <summary>Stub: remembers the switch until Somike closes. The tray work replaces it with the real one.</summary>
public static class Autostart
{
    public static bool IsEnabled { get; private set; }
    public static bool TrySet(bool enabled) { IsEnabled = enabled; return true; }
}
