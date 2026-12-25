// The JSON messages of docs/engine-contract.md, except the soundboard's
// ("sb.*", see soundboard_bridge.h). Pure (no Win32), so it is unit-tested.
// All strings are UTF-8.
#pragma once

#include <map>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

#include "somike/core/hotkey.h"
#include "somike/dsp/voice_settings.h"

namespace somike::app {

struct UiSource {
    std::string id;        // lower-case executable name, or "system"
    std::string name;      // "Spotify"
    std::string icon_key;  // key into the icons map (empty: no icon)
    bool running = false;  // a process of this app exists
    bool active = false;   // currently producing sound
    bool system = false;   // the "All system audio" entry
    bool voice_chat = false;  // carries other people's voices: they would hear themselves
};

struct UiMic {
    std::string id;
    std::string name;
    bool is_default = false;
    bool installed = false;  // Somike is set up on this microphone
};

enum class LivePhase { Off, Live, Waiting, Error };

struct UiState {
    bool setup_view = false;  // injector not installed on the selected mic
    bool setup_busy = false;
    std::string setup_message;
    bool setup_error = false;

    std::vector<UiMic> mics;
    std::string mic_id;
    bool mic_muted_in_windows = false;
    bool mic_mute_in_device = false;  // see core::EndpointMute

    bool installed = false;
    bool enhancements_off = false;
    bool needs_update = false;  // running setup again would improve the installation
    bool mic_in_use = false;    // an app has the microphone open (APO alive)
    bool not_running = false;   // an app has it open, but Windows did not load the APO
    std::string effect_pack;    // Windows effect pack selected on the microphone, "" if none

    std::vector<UiSource> sources;
    std::string source_id;

    bool live_on = false;
    LivePhase live_phase = LivePhase::Off;
    std::string live_message;

    float gain = 1.0f;
    bool mute_mic = false;
};

[[nodiscard]] std::string SerializeStateMessage(const UiState& state);
[[nodiscard]] std::string SerializeIconsMessage(const std::map<std::string, std::string>& icons);
[[nodiscard]] std::string SerializeToastMessage(std::string_view text, bool error);
[[nodiscard]] std::string SerializeLevelMessage(float level);  // 0..1

// ---- app settings -----------------------------------------------------------

struct UiAppSettings {
    core::Hotkey live_hotkey;
    bool live_hotkey_failed = false;  // another program owns the combination
};
[[nodiscard]] std::string SerializeAppSettings(const UiAppSettings& settings);

// The "liveHotkey" of an "app.set" command; an empty hotkey clears it.
[[nodiscard]] std::optional<core::Hotkey> ParseLiveHotkey(std::string_view json);

// ---- setup ------------------------------------------------------------------

struct SetupPreflight {
    std::vector<std::string> using_mic;  // apps recording right now
    std::vector<std::string> playing;    // apps playing right now
    std::string effect_pack;
    bool enhancements_off = false;
    bool driver_effect = false;  // setup needs strategy "composite"
};
[[nodiscard]] std::string SerializePreflight(const SetupPreflight& preflight);

enum class SetupAction { Install, Uninstall };
enum class SetupOutcome { Ok, Cancelled, Refused, Failed };
[[nodiscard]] std::string SerializeSetupResult(SetupAction action, std::string_view mic_id,
                                               SetupOutcome outcome, std::string_view message,
                                               bool restart_pc = false);

// The "strategy" of a "setup" command, "" if omitted.
[[nodiscard]] std::string ParseStrategy(std::string_view json);

// ---- commands ---------------------------------------------------------------

struct UiCommand {
    std::string cmd;
    std::string id;
    std::optional<double> number;
    std::optional<bool> flag;
    std::optional<double> hwnd;  // of "ready"
};

// Returns nullopt for malformed input (not JSON, no "cmd" string).
[[nodiscard]] std::optional<UiCommand> ParseCommand(std::string_view json);

// ---- microphone page --------------------------------------------------------

// The app's own capture of the microphone (level meter, "hear myself").
enum class MicTestState { Off, Running, NoAccess, Failed };

struct UiVoiceMeter {
    bool live = false;            // there is a level to show
    bool from_effect = false;     // measured inside Somike's audio effect
    bool effect_missing = false;  // the microphone is open, but the effect does not answer
    float level_db = -100.0f;     // after volume, before the gate
    float output_db = -100.0f;    // what others hear
    float reduction_db = 0.0f;    // compressor + limiter
    float speech = -1.0f;         // speech probability, negative if unknown
    bool gate_open = true;
    bool suppressing = false;     // noise suppression is running
};

[[nodiscard]] std::string SerializeVoiceState(const dsp::VoiceParams& params, bool monitoring,
                                              MicTestState test);
[[nodiscard]] std::string SerializeVoiceMeter(const UiVoiceMeter& meter);

// Applies the "settings" object of a "mic.set" command to `params` (missing
// or mistyped fields keep their value; the result is sanitised). Returns
// false for malformed messages.
[[nodiscard]] bool ApplyVoiceSettings(std::string_view json, dsp::VoiceParams& params);

}  // namespace somike::app
