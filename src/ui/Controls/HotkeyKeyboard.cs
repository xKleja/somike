using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Somike.Controls;

/// <summary>Names of keys, from the keyboard layout in use.</summary>
public static unsafe partial class HotkeyKeyboard
{
    public static nint CurrentLayout => GetKeyboardLayout(0);

    /// <summary>"Ctrl", "Alt", "M"</summary>
    public static IReadOnlyList<string> Parts(uint vk, uint mods, nint layout)
    {
        var parts = Modifiers(mods);
        if (vk != 0) parts.Add(KeyName(vk, layout));
        return parts;
    }

    public static List<string> Modifiers(uint mods)
    {
        var parts = new List<string>(5);
        if ((mods & HotkeyRules.Control) != 0) parts.Add("Ctrl");
        if ((mods & HotkeyRules.Alt) != 0) parts.Add("Alt");
        if ((mods & HotkeyRules.Shift) != 0) parts.Add("Shift");
        if ((mods & HotkeyRules.Win) != 0) parts.Add("Win");
        return parts;
    }

    public static string Text(uint vk, uint mods) => vk == 0 ? "" : string.Join("+", Parts(vk, mods, CurrentLayout));

    public static string KeyName(uint vk, nint layout) => FixedName(vk) ?? CharacterOf(vk, layout) ?? SystemName(vk, layout) ?? $"Key {vk}";

    /// <summary>What Ctrl+Alt (AltGr) with this key types on the layout, e.g. "@" on German keyboards; else null.</summary>
    public static string? AltGrCharacter(uint vk, uint mods, nint layout)
    {
        if ((mods & ~HotkeyRules.Shift) != (HotkeyRules.Control | HotkeyRules.Alt)) return null;
        var state = stackalloc byte[256];
        new Span<byte>(state, 256).Clear();
        state[0x11] = state[0x12] = 0x80;
        if ((mods & HotkeyRules.Shift) != 0) state[0x10] = 0x80;
        var text = stackalloc char[8];
        const uint leaveKeyboardStateAlone = 4;
        var length = ToUnicodeEx(vk, MapVirtualKeyExW(vk, VkToScanCode, layout), state, text, 8, leaveKeyboardStateAlone, layout);
        if (length < 0) return text[0].ToString();  // dead key
        return length > 0 && !char.IsControl(text[0]) ? new string(text, 0, length) : null;
    }

    private static string? FixedName(uint vk) => vk switch
    {
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        >= 0x60 and <= 0x69 => $"Num {vk - 0x60}",
        0x6A => "Num *", 0x6B => "Num +", 0x6C => "Num separator", 0x6D => "Num -", 0x6E => "Num .", 0x6F => "Num /",
        0x08 => "Backspace", 0x09 => "Tab", 0x0D => "Enter", 0x13 => "Pause", 0x14 => "Caps Lock", 0x1B => "Esc", 0x20 => "Space",
        0x21 => "Page up", 0x22 => "Page down", 0x23 => "End", 0x24 => "Home",
        0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down",
        0x2C => "Print Screen", 0x2D => "Insert", 0x2E => "Delete", 0x90 => "Num Lock", 0x91 => "Scroll Lock",
        0xAD => "Mute", 0xAE => "Volume down", 0xAF => "Volume up",
        0xB0 => "Next track", 0xB1 => "Previous track", 0xB2 => "Stop media", 0xB3 => "Play/pause",
        0xB4 => "Mail", 0xB5 => "Media player", 0xB6 => "App 1", 0xB7 => "App 2",
        _ => null,
    };

    private static string? CharacterOf(uint vk, nint layout)
    {
        // The top bit marks dead keys; the character is still what is printed on the key.
        var c = (char)(MapVirtualKeyExW(vk, VkToCharacter, layout) & 0xFFFF);
        return c == 0 || char.IsControl(c) || char.IsWhiteSpace(c) ? null : char.ToUpperInvariant(c).ToString();
    }

    private static string? SystemName(uint vk, nint layout)
    {
        var scanCode = MapVirtualKeyExW(vk, VkToScanCodeEx, layout);
        if (scanCode == 0) return null;
        var lParam = (int)((scanCode & 0xFF) << 16 | ((scanCode & 0xFF00) != 0 ? 1u << 24 : 0));
        var text = stackalloc char[64];
        var length = GetKeyNameTextW(lParam, text, 64);
        return length > 0 ? new string(text, 0, length) : null;
    }

    private const uint VkToScanCode = 0, VkToCharacter = 2, VkToScanCodeEx = 4;

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetKeyboardLayout(uint thread);
    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint MapVirtualKeyExW(uint code, uint mapType, nint layout);
    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ToUnicodeEx(uint vk, uint scanCode, byte* state, char* text, int size, uint flags, nint layout);
    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetKeyNameTextW(int lParam, char* text, int size);
}
