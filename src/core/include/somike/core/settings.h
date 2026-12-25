#pragma once

#include <windows.h>

#include <string>
#include <string_view>
#include <vector>

#include "somike/core/hotkey.h"
#include "somike/dsp/voice_settings.h"

namespace somike::core {

// User preferences, persisted as UTF-8 "key=value" lines:
//
//   # Somike settings
//   source=Spotify.exe               "system": all system audio; empty: nothing chosen
//   recent=Spotify.exe|Spotify|C:\...  apps the user chose, the last one first
//   microphone={0.0.1.00000000}.{...}
//   inject_gain=1.00
//   mute_microphone=false
//   voice_gain_db=0.0
//   voice_high_pass=false
//   voice_noise_suppression=false
//   voice_suppression=1.00
//   voice_gate=false
//   voice_gate_threshold_db=-50.0
//   voice_compressor=false
//   voice_limiter=true
//   live_hotkey=77,3,Ctrl+Alt+M      virtual key, MOD_* bits, label; empty: none
struct RecentApp {
    std::wstring executable;  // "Spotify.exe"
    std::wstring name;        // "Spotify"
    std::wstring image_path;  // where it was last seen, for the icon

    bool operator==(const RecentApp&) const = default;
};

inline constexpr std::size_t kMaxRecentApps = 8;
inline constexpr wchar_t kSystemAudio[] = L"system";

struct Settings {
    std::wstring source_executable;  // kSystemAudio, or empty: nothing chosen yet
    std::vector<RecentApp> recent;   // at most kMaxRecentApps
    std::wstring microphone_id;      // empty: default capture device
    float inject_gain = 1.0f;        // 0.0 .. 2.0
    bool mute_microphone = false;
    dsp::VoiceParams voice;          // the microphone page
    Hotkey live_hotkey{'M', kModControl | kModAlt, "Ctrl+Alt+M"};

    bool operator==(const Settings&) const = default;
};

// Pure codec (unit-tested). Unknown keys are ignored, invalid values keep
// their defaults.
[[nodiscard]] Settings ParseSettings(std::string_view text);
[[nodiscard]] std::string SerializeSettings(const Settings& settings);

// Pure. Puts the app first, or brings an app that is already there up to date.
// Returns false when nothing changed.
bool RememberApp(std::vector<RecentApp>& recent, const RecentApp& app);
bool ForgetApp(std::vector<RecentApp>& recent, std::wstring_view executable);

// %APPDATA%\Somike\settings.ini
[[nodiscard]] std::wstring DefaultSettingsPath();

[[nodiscard]] Settings LoadSettings(const std::wstring& path);
// Atomic replace (write temp file, then rename).
[[nodiscard]] HRESULT SaveSettings(const std::wstring& path, const Settings& settings);

}  // namespace somike::core
