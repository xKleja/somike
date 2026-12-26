#include "json_util.h"

#include <cmath>

#include "soundboard_library.h"

namespace somike::app {

using nlohmann::json;

std::string GetString(const json& object, const char* key) {
    const auto it = object.find(key);
    return it != object.end() && it->is_string() ? it->get<std::string>() : std::string{};
}

std::optional<double> GetNumber(const json& object, const char* key) {
    const auto it = object.find(key);
    if (it == object.end() || !it->is_number()) {
        return std::nullopt;
    }
    const double value = it->get<double>();
    return std::isfinite(value) ? std::optional<double>(value) : std::nullopt;
}

std::optional<bool> GetBool(const json& object, const char* key) {
    const auto it = object.find(key);
    return it != object.end() && it->is_boolean() ? std::optional<bool>(it->get<bool>()) : std::nullopt;
}

json HotkeyJson(const core::Hotkey& hotkey) {
    return {{"vk", hotkey.vk}, {"mods", hotkey.mods}, {"label", hotkey.label}};
}

core::Hotkey HotkeyFrom(const json& object) {
    core::Hotkey hotkey;
    if (!object.is_object()) {
        return hotkey;
    }
    const auto vk = GetNumber(object, "vk");
    const auto mods = GetNumber(object, "mods").value_or(0.0);
    if (vk && *vk >= 1 && *vk <= 0xFE && mods >= 0 && mods <= 0xF) {
        hotkey.vk = static_cast<std::uint32_t>(*vk);
        hotkey.mods = static_cast<std::uint32_t>(mods);
        hotkey.label = CleanText(GetString(object, "label"), 40);
    }
    return hotkey;
}

double Rounded(double value, double step) {
    return std::isfinite(value) ? std::round(value / step) * step : 0.0;
}

std::string Dump(const json& value) { return value.dump(-1, ' ', false, json::error_handler_t::replace); }

}  // namespace somike::app
