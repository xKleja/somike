namespace Somike.Controls;

public enum HotkeyProblem { None, ModifierOnly, NeedsModifier, NumberPadOff, UsedByWindows, Unusable }

/// <summary>
/// Which keys can be a global hotkey. Matches IsAllowedHotkey in the engine; the engine has the last word.
/// Modifiers are RegisterHotKey's: Alt 1, Ctrl 2, Shift 4, Win 8.
/// </summary>
public static class HotkeyRules
{
    public const uint Alt = 1, Control = 2, Shift = 4, Win = 8;

    public static HotkeyProblem Check(uint vk, uint mods)
    {
        if (IsModifier(vk)) return HotkeyProblem.ModifierOnly;
        // Mouse buttons, the menu key, and codes that input methods send instead of a key.
        if (vk is <= 0x06 or 0x5D or 0xE5 or 0xE7 or > 0xFE || (mods & ~0xFu) != 0) return HotkeyProblem.Unusable;
        if (IsUsedByWindows(vk, mods)) return HotkeyProblem.UsedByWindows;
        return (mods & ~Shift) != 0 || WorksAlone(vk) ? HotkeyProblem.None : HotkeyProblem.NeedsModifier;
    }

    /// <summary>
    /// With Num Lock off, or with Shift held, the number pad sends the arrow and paging keys, without the
    /// extended flag that the real ones have. A hotkey on the number would not fire then.
    /// </summary>
    public static bool IsNumberPadOff(uint vk, uint scanCode, bool extended) =>
        !extended && scanCode is >= 0x47 and <= 0x53 && vk is 0x0C or (>= 0x21 and <= 0x28) or 0x2D or 0x2E;

    public static bool IsModifier(uint vk) => vk is (>= 0x10 and <= 0x12) or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5);

    /// <summary>Keys that do not get in the way of typing: F1-F24, number pad, Pause, Scroll Lock, media keys.</summary>
    public static bool WorksAlone(uint vk) =>
        vk is (>= 0x70 and <= 0x87) or (>= 0x60 and <= 0x6F) or (>= 0xAD and <= 0xB7) or 0x13 or 0x91;

    /// <summary>Ctrl or Alt with one ordinary key is usually a command in other programs (Ctrl+C).</summary>
    public static bool TakesCommonShortcut(uint vk, uint mods) => mods is Control or Alt && !WorksAlone(vk);

    public static string Explain(HotkeyProblem problem) => problem switch
    {
        HotkeyProblem.NeedsModifier => "Add Ctrl, Alt or Win. Only F keys, the number pad, Pause, Scroll Lock and media keys work alone.",
        HotkeyProblem.ModifierOnly => "Press another key together with it.",
        HotkeyProblem.NumberPadOff => "The number pad works with Num Lock on and without Shift.",
        HotkeyProblem.UsedByWindows => "Windows uses this combination. Press another one.",
        HotkeyProblem.Unusable => "This key can't be a hotkey. Press another one.",
        _ => "",
    };

    private static bool IsUsedByWindows(uint vk, uint mods) => (vk, mods) switch
    {
        (0x73, Alt) => true,                                    // Alt+F4
        (0x09, Alt or (Alt | Shift) or (Control | Alt)) => true, // Alt+Tab
        (0x1B, Alt or Control or (Control | Shift)) => true,     // Alt+Esc, Start, Task Manager
        (0x20, Alt) => true,                                    // window menu
        (0x2E, Control | Alt) => true,
        (0x4C, Win) => true,                                    // lock
        _ => false,
    };
}
