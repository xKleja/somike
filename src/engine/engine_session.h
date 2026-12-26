// What the engine does with the UI's commands, and what it reports back
// (docs/engine-contract.md). Lives on the engine thread.
//
// State flows one way: AppController -> JSON -> UI, a few times per second and
// only when it changed. Elevated work (setup) runs on a worker thread.
#pragma once

#include <windows.h>

#include <optional>
#include <set>
#include <string>

#include "app_controller.h"
#include "app_state.h"
#include "engine_thread.h"
#include "icon_cache.h"
#include "somike/core/elevated_tool.h"
#include "soundboard_bridge.h"

namespace somike::engine {

class EngineSession {
public:
    EngineSession(EngineThread& host, HWND hwnd, const EnginePaths& paths);
    ~EngineSession();
    EngineSession(const EngineSession&) = delete;
    EngineSession& operator=(const EngineSession&) = delete;

    void HandleCommand(const std::string& json);
    void OnTimer(WPARAM id);
    void OnHotkey(WPARAM id);
    void OnBackgroundWork() { bridge_.OnWake(); }

private:
    void OnReady(const app::UiCommand& command);
    void OnVoiceCommand(const app::UiCommand& command, const std::string& json);
    void OnLiveHotkey(const std::string& json);
    void SetUiVisible(bool visible);
    void SetCapturing(bool capturing);
    void RegisterLiveHotkey();

    struct SetupJob {
        app::SetupAction action;
        std::wstring mic_id;
        std::string mic_name;
        std::string effect_pack;  // selected on the microphone before
    };
    void RunSetup(app::SetupAction action, const std::wstring& mic_id, const std::string& strategy);
    void OnSetupFinished(const SetupJob& job, const core::ElevatedToolResult& result);

    void PushAll();
    void PushIcons();
    void PushVoiceMeter();
    void UpdateMeters();
    void Send(const std::string& json);  // nothing goes out before "ready"
    // Sends `json` unless `last` holds the same text already.
    void PushIfChanged(std::string json, std::string& last);

    EngineThread& host_;
    const HWND hwnd_;
    const std::wstring data_directory_;
    app::AppController controller_;
    app::SoundboardBridge bridge_;
    app::IconCache icons_;

    bool ready_ = false;
    HWND owner_ = nullptr;  // for the Windows permission prompt
    std::optional<bool> ui_visible_;
    bool voice_page_open_ = false;
    bool capturing_hotkey_ = false;
    bool live_hotkey_registered_ = false;
    bool setup_running_ = false;

    std::string last_state_;
    std::string last_settings_;
    std::string last_voice_;
    std::string last_meter_;
    std::string last_level_;
    std::set<std::string> sent_icons_;
};

}  // namespace somike::engine
