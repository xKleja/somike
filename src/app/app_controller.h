// The application logic behind the engine's messages. Nothing in here touches
// HWNDs or JSON.
//
// Plug and play behaviour lives here:
//   * sources are grouped per app and captured from the root of the app's
//     process tree (multi-process apps such as Spotify, Chrome, Discord);
//   * "live" is a wish, not a one-shot action: while it is on, the route is
//     (re)attached automatically when the app starts, restarts, or the audio
//     service restarts, and shows "waiting" while the app is not running.
#pragma once

#include <windows.h>

#include <cstdint>
#include <map>
#include <optional>
#include <set>
#include <string>
#include <vector>

#include "app_state.h"
#include "soundboard.h"
#include "somike/core/audio_devices.h"
#include "somike/core/injector_status.h"
#include "somike/core/router.h"
#include "somike/core/settings.h"
#include "voice_controller.h"

namespace somike::app {

inline constexpr wchar_t kSystemSource[] = L"system";

struct SourceEntry {
    std::wstring id;          // lower-case executable name, or kSystemSource
    std::wstring executable;  // "Spotify.exe"
    std::wstring name;        // "Spotify"
    std::wstring image_path;  // for the icon; may be empty
    DWORD root_pid = 0;       // capture target; 0 when not running
    bool running = false;
    bool active = false;      // producing sound right now
    bool system = false;
    bool voice_chat = false;  // see UiSource::voice_chat
};

class AppController {
public:
    AppController(std::wstring settings_path, std::wstring soundboard_directory);
    ~AppController();
    AppController(const AppController&) = delete;
    AppController& operator=(const AppController&) = delete;

    // Periodic work, called ~4x per second on the engine thread.
    void Tick(std::uint64_t now_ms);
    // Nobody looks at the lists: enumerate apps and devices less often.
    void SetVisible(bool visible);
    // Re-enumerate apps, microphones and the installation right away.
    void RefreshNow();

    // --- user actions ------------------------------------------------------------
    void SelectSource(const std::wstring& id);  // lower-case exe name or kSystemSource
    void ForgetSource(const std::wstring& id);  // only apps that are not running
    void SetLive(bool on);
    void ToggleLive() { SetLive(!live_requested_); }
    void SetInjectGain(float gain);
    void SetMuteMicrophone(bool mute);
    void SelectMicrophone(const std::wstring& id);

    // The microphone page: applied at once in every app that uses a microphone
    // Somike is set up on, and kept while Somike is closed.
    void SetVoiceParams(const dsp::VoiceParams& params);
    [[nodiscard]] const dsp::VoiceParams& voice_params() const noexcept { return settings_.voice; }
    [[nodiscard]] VoiceController& voice() noexcept { return voice_; }

    // Refused with a user-facing reason ("" when set) if the key is unusable
    // or belongs to a sound.
    [[nodiscard]] std::string SetLiveHotkey(const core::Hotkey& hotkey);
    [[nodiscard]] const core::Hotkey& live_hotkey() const noexcept { return settings_.live_hotkey; }

    // What the user should know before Windows Audio restarts. Read-only.
    [[nodiscard]] SetupPreflight CheckSetup() const;
    // Setup progress; the engine session runs the elevated helper.
    void SetSetupProgress(bool busy, std::wstring message, bool error);

    // --- queries --------------------------------------------------------------------
    [[nodiscard]] const std::wstring& selected_microphone_id() const noexcept { return mic_id_; }
    // Empty for an id that is not an active microphone.
    [[nodiscard]] std::wstring MicrophoneName(const std::wstring& id) const;
    [[nodiscard]] const std::vector<SourceEntry>& sources() const noexcept { return sources_; }
    [[nodiscard]] const core::InjectorStatus& injector() const noexcept { return injector_; }
    // Somike is set up on the selected microphone: routed audio and sounds reach it.
    [[nodiscard]] bool mic_ready() const noexcept;

    [[nodiscard]] Soundboard& soundboard() noexcept { return soundboard_; }

    [[nodiscard]] UiState BuildUiState() const;
    // Level of the routed app audio (0..1) with a short fall time; call ~20x per second.
    [[nodiscard]] float ReadLevel();
    void SaveSettings();

private:
    struct Target {
        DWORD pid = 0;
        bool system = false;
        bool operator==(const Target&) const = default;
    };

    void RefreshSources();
    void RefreshMicrophones();
    void RefreshInjector();
    void UpdateRoute(std::uint64_t now_ms);
    void MarkDirty();
    void StopRoute();
    [[nodiscard]] const SourceEntry* SelectedSource() const;
    [[nodiscard]] std::wstring CachedFriendlyName(const std::wstring& image_path,
                                                  const std::wstring& executable);

    std::wstring settings_path_;
    core::Settings settings_;
    bool settings_dirty_ = false;
    core::Router router_;
    Soundboard soundboard_;  // after router_: detaches from it before the router goes
    VoiceController voice_;

    std::vector<SourceEntry> sources_;
    std::wstring source_id_;  // empty: nothing chosen yet (first run)
    struct SeenApp {
        std::wstring executable;
        std::wstring image_path;
    };
    std::map<std::wstring, std::wstring> names_;  // image path -> friendly name
    std::map<std::wstring, SeenApp> seen_;        // source id -> app seen this session

    std::vector<core::AudioEndpoint> microphones_;
    std::set<std::wstring> installed_mics_;  // ids Somike is set up on
    std::wstring mic_id_;
    core::EndpointMute mic_mute_;
    core::InjectorStatus injector_{};
    int unanswered_ = 0;  // status checks in a row where an app records, but the effect does not run
    bool outdated_ = false;  // see core::InstallationOutdated()

    bool live_requested_ = false;
    LivePhase phase_ = LivePhase::Off;
    std::wstring live_message_;
    std::optional<Target> active_target_;
    std::uint64_t next_retry_ms_ = 0;
    unsigned route_failures_ = 0;  // in a row
    float level_ = 0.0f;

    bool visible_ = false;
    bool setup_busy_ = false;
    std::wstring setup_message_;
    bool setup_error_ = false;

    std::uint64_t next_sources_ms_ = 0;
    std::uint64_t next_status_ms_ = 0;
    std::uint64_t next_mics_ms_ = 0;
    std::uint64_t next_save_ms_ = 0;
};

}  // namespace somike::app
