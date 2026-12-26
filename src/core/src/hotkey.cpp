#include "somike/core/hotkey.h"

namespace somike::core {

bool IsAllowedHotkey(std::uint32_t vk, std::uint32_t mods) noexcept {
    if (vk == 0 || vk > 0xFE || (mods & ~0xFu) != 0) {
        return false;
    }
    // Modifier keys on their own (Shift, Ctrl, Alt, Win, Apps, left/right variants).
    if ((vk >= 0x10 && vk <= 0x12) || vk == 0x5B || vk == 0x5C || vk == 0x5D || (vk >= 0xA0 && vk <= 0xA5)) {
        return false;
    }
    if (vk <= 0x06) {
        return false;  // mouse buttons
    }
    if (mods != 0 && mods != kModShift) {
        return true;
    }
    const bool function_key = vk >= 0x70 && vk <= 0x87;  // F1..F24
    const bool numpad = vk >= 0x60 && vk <= 0x6F;        // Num 0..9, * + , - . /
    const bool media = vk >= 0xAD && vk <= 0xB7;         // volume, media, app keys
    const bool special = vk == 0x13 || vk == 0x91;       // Pause, Scroll Lock
    return function_key || numpad || media || special;
}

}  // namespace somike::core
