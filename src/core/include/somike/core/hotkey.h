// A global hotkey in RegisterHotKey terms. Pure (no Win32), so it is unit-tested.
#pragma once

#include <cstdint>
#include <string>

namespace somike::core {

struct Hotkey {
    std::uint32_t vk = 0;    // virtual-key code; 0 = none
    std::uint32_t mods = 0;  // MOD_ALT 1 | MOD_CONTROL 2 | MOD_SHIFT 4 | MOD_WIN 8
    std::string label;       // as shown to the user, e.g. "Ctrl+Alt+1"

    [[nodiscard]] bool empty() const noexcept { return vk == 0; }
    [[nodiscard]] bool SameKeys(const Hotkey& other) const noexcept {
        return !empty() && vk == other.vk && mods == other.mods;
    }
    bool operator==(const Hotkey&) const = default;
};

inline constexpr std::uint32_t kModAlt = 0x1;
inline constexpr std::uint32_t kModControl = 0x2;
inline constexpr std::uint32_t kModShift = 0x4;
inline constexpr std::uint32_t kModWin = 0x8;

// Without a modifier (or only with Shift) just keys that do not break typing
// are allowed: F1-F24, the numeric keypad, Pause, Scroll Lock and the media
// keys. Modifier keys alone and mouse buttons are not hotkeys.
[[nodiscard]] bool IsAllowedHotkey(std::uint32_t vk, std::uint32_t mods) noexcept;

}  // namespace somike::core
