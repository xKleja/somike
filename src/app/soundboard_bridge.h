// Connects the soundboard to the engine's messages: "sb.*" commands, global
// hotkeys and state pushes (docs/engine-contract.md).
#pragma once

#include <windows.h>

#include <cstdint>
#include <functional>
#include <optional>
#include <set>
#include <string>
#include <utility>
#include <vector>

#include "soundboard.h"

namespace somike::app {

class AppController;

class SoundboardBridge final : public SoundboardListener {
public:
    SoundboardBridge(AppController& controller, std::function<void(const std::string&)> post_json);
    ~SoundboardBridge();
    SoundboardBridge(const SoundboardBridge&) = delete;
    SoundboardBridge& operator=(const SoundboardBridge&) = delete;

    void Attach(HWND hwnd);
    void Detach();
    void OnUiReady();
    void HandleCommand(const std::string& cmd, const std::string& json);
    // The UI records a new hotkey: the current ones must not fire meanwhile.
    void SetCapturing(bool capturing);
    // Something else changed what RegisterHotKey may answer: try again.
    void RetryHotkeys();
    // WM_HOTKEY; returns false for ids that are not the soundboard's.
    bool HandleHotkey(WPARAM id);
    void OnWake();
    void Tick();

private:
    void OnSoundboardToast(const std::string& text, bool error) override;
    void OnSearchResults(const SearchResults& results) override;
    void OnOnlineState(const std::string& item_id, OnlineState state) override;

    void Refresh();
    void ApplyHotkeys();
    void UnregisterHotkeys();
    void PushLibrary(bool force);
    void PushPlaying(bool force);
    void Post(const std::string& json);

    AppController& controller_;
    Soundboard& soundboard_;
    std::function<void(const std::string&)> post_json_;
    HWND hwnd_ = nullptr;
    bool ui_ready_ = false;
    bool capturing_ = false;
    std::vector<std::pair<int, std::string>> registered_;  // hotkey id -> sound id ("" = stop all)
    std::set<std::string> hotkey_failed_;                  // sound ids, "" = the stop-all key
    std::string applied_hotkeys_;
    std::uint64_t hotkeys_generation_ = 0;  // changes whenever hotkey_failed_ may change
    // What the last library push was built from: the library JSON is only
    // built again when one of these changed (it can hold 500 sounds).
    struct LibraryStamp {
        std::uint64_t revision = 0;
        std::uint64_t hotkeys = 0;
        bool ready = false;
        bool operator==(const LibraryStamp&) const = default;
    };
    std::optional<LibraryStamp> pushed_library_;
    std::string last_playing_;
};

}  // namespace somike::app
