// Small helpers for untrusted JSON: a missing or mistyped field is never an error.
#pragma once

#include <cstddef>
#include <optional>
#include <string>

#include <nlohmann/json.hpp>

#include "somike/core/hotkey.h"

namespace somike::app {

[[nodiscard]] std::string GetString(const nlohmann::json& object, const char* key);
[[nodiscard]] std::optional<double> GetNumber(const nlohmann::json& object, const char* key);  // finite
[[nodiscard]] std::optional<bool> GetBool(const nlohmann::json& object, const char* key);

[[nodiscard]] nlohmann::json HotkeyJson(const core::Hotkey& hotkey);
// {vk,mods,label}; vk 0 or anything malformed gives an empty hotkey. Whether
// the key is a sensible choice is up to core::IsAllowedHotkey().
[[nodiscard]] core::Hotkey HotkeyFrom(const nlohmann::json& object);

// Rounded to `step`, so equal states serialise to equal text.
[[nodiscard]] double Rounded(double value, double step);

// Compact text; invalid UTF-8 (odd app or file names) is replaced, not thrown.
[[nodiscard]] std::string Dump(const nlohmann::json& value);

}  // namespace somike::app
