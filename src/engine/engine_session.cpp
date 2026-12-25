#include "engine_session.h"

#include <shellapi.h>

#include <map>
#include <string_view>
#include <thread>
#include <vector>

#include "somike/common/hresult.h"
#include "somike/common/log.h"
#include "somike/common/strings.h"
#include "somike/core/com_init.h"
#include "somike/installer/endpoint_id.h"

namespace somike::engine {

using app::SetupAction;
using app::SetupOutcome;

namespace {

constexpr UINT_PTR kTickTimer = 1;
constexpr UINT kTickMs = 250;
constexpr UINT_PTR kMeterTimer = 2;  // only while a level is on screen
constexpr UINT kMeterMs = 50;
constexpr int kLiveHotkeyId = 1;
// Exit codes of somike-apoctl.
constexpr DWORD kExitRefused = 3;      // would displace a driver effect
constexpr DWORD kExitRestartPc = 5;    // done, but the PC has to be restarted; its last line says why
constexpr DWORD kExitFailedRestartPc = 6;

std::string LastLine(std::string_view report) {
    report = text::Trim(report);
    const auto newline = report.find_last_of('\n');
    return std::string(text::Trim(newline == std::string_view::npos ? report : report.substr(newline + 1)));
}

// "Microphone (Corsair HS80 ...)" -> "Corsair HS80 ..."
std::string ShortDeviceName(const std::wstring& name) {
    const auto open = name.rfind(L'(');
    if (open != std::wstring::npos && name.back() == L')' && open + 2 < name.size()) {
        return text::ToUtf8(std::wstring_view(name).substr(open + 1, name.size() - open - 2));
    }
    return text::ToUtf8(name);
}

void OpenInShell(const std::wstring& target) {
    ::ShellExecuteW(nullptr, L"open", target.c_str(), nullptr, nullptr, SW_SHOWNORMAL);
}

}  // namespace

EngineSession::EngineSession(EngineThread& host, HWND hwnd, const EnginePaths& paths)
    : host_(host),
      hwnd_(hwnd),
      data_directory_(paths.data),
      controller_(paths.settings, paths.soundboard),
      bridge_(controller_, [this](const std::string& json) { Send(json); }) {
    controller_.soundboard().SetWakeCallback([weak = host.weak_from_this()] {
        if (const auto engine = weak.lock()) {
            engine->Run([](EngineSession& session) { session.OnBackgroundWork(); });
        }
    });
    RegisterLiveHotkey();  // first: it wins over a sound that uses the same keys
    bridge_.Attach(hwnd_);
    ::SetTimer(hwnd_, kTickTimer, kTickMs, nullptr);
}

EngineSession::~EngineSession() {
    ::KillTimer(hwnd_, kTickTimer);
    ::KillTimer(hwnd_, kMeterTimer);
    if (live_hotkey_registered_) {
        ::UnregisterHotKey(hwnd_, kLiveHotkeyId);
    }
    bridge_.Detach();
}

// ---------------------------------------------------------------------------
// commands
// ---------------------------------------------------------------------------
void EngineSession::HandleCommand(const std::string& json) {
    const std::optional<app::UiCommand> command = app::ParseCommand(json);
    if (!command) {
        log::Warn(L"Malformed command ignored");
        return;
    }
    const std::string& cmd = command->cmd;
    const std::wstring id = text::FromUtf8(command->id);
    if (cmd.starts_with("sb.")) {
        bridge_.HandleCommand(cmd, json);
        return;
    }
    if (cmd.starts_with("mic.")) {
        OnVoiceCommand(*command, json);
    } else if (cmd == "ready") {
        OnReady(*command);
    } else if (cmd == "ui.visible" && command->flag) {
        SetUiVisible(*command->flag);
    } else if (cmd == "selectSource") {
        controller_.SelectSource(id);
    } else if (cmd == "forgetSource") {
        controller_.ForgetSource(id);
    } else if (cmd == "selectMic") {
        controller_.SelectMicrophone(id);
    } else if (cmd == "setLive" && command->flag) {
        controller_.SetLive(*command->flag);
    } else if (cmd == "toggleLive") {
        controller_.ToggleLive();
    } else if (cmd == "setGain" && command->number) {
        controller_.SetInjectGain(static_cast<float>(*command->number));
    } else if (cmd == "setMuteMic" && command->flag) {
        controller_.SetMuteMicrophone(*command->flag);
    } else if (cmd == "setup.check") {
        Send(app::SerializePreflight(controller_.CheckSetup()));
    } else if (cmd == "setup") {
        RunSetup(SetupAction::Install, controller_.selected_microphone_id(), app::ParseStrategy(json));
    } else if (cmd == "uninstall") {
        RunSetup(SetupAction::Uninstall, id.empty() ? controller_.selected_microphone_id() : id, {});
    } else if (cmd == "app.set") {
        OnLiveHotkey(json);
    } else if (cmd == "hotkey.capture" && command->flag) {
        SetCapturing(*command->flag);
    } else if (cmd == "refresh") {
        controller_.RefreshNow();
    } else if (cmd == "openLogs") {
        OpenInShell(data_directory_ + L"\\");
    } else {
        log::Warn(L"Unknown command '{}'", text::FromUtf8(cmd));
        return;
    }
    PushAll();
}

void EngineSession::OnReady(const app::UiCommand& command) {
    const double hwnd = command.hwnd.value_or(0.0);
    const HWND owner = hwnd > 0.0 ? reinterpret_cast<HWND>(static_cast<ULONG_PTR>(hwnd)) : nullptr;
    owner_ = ::IsWindow(owner) ? owner : nullptr;
    ready_ = true;
    voice_page_open_ = false;
    last_state_.clear();
    last_settings_.clear();
    last_voice_.clear();
    last_level_.clear();
    sent_icons_.clear();
    UpdateMeters();
    bridge_.OnUiReady();
    SetCapturing(false);
}

void EngineSession::SetUiVisible(bool visible) {
    ui_visible_ = visible;
    controller_.SetVisible(visible);
    if (visible) {
        // The program that owned a failed hotkey may be gone by now.
        if (!live_hotkey_registered_) {
            RegisterLiveHotkey();
        }
        bridge_.RetryHotkeys();
    } else if (capturing_hotkey_) {
        SetCapturing(false);
    }
    UpdateMeters();
}

void EngineSession::OnLiveHotkey(const std::string& json) {
    const std::optional<core::Hotkey> hotkey = app::ParseLiveHotkey(json);
    if (!hotkey) {
        return;
    }
    if (const std::string error = controller_.SetLiveHotkey(*hotkey); !error.empty()) {
        Send(app::SerializeToastMessage(error, true));
    }
    RegisterLiveHotkey();
    last_settings_.clear();  // answer even when refused, so the UI shows what counts
}

// ---------------------------------------------------------------------------
// hotkeys
// ---------------------------------------------------------------------------
void EngineSession::SetCapturing(bool capturing) {
    capturing_hotkey_ = capturing;
    RegisterLiveHotkey();
    bridge_.SetCapturing(capturing);
}

void EngineSession::RegisterLiveHotkey() {
    if (live_hotkey_registered_) {
        ::UnregisterHotKey(hwnd_, kLiveHotkeyId);
        live_hotkey_registered_ = false;
    }
    const core::Hotkey& hotkey = controller_.live_hotkey();
    if (capturing_hotkey_ || hotkey.empty()) {
        return;
    }
    live_hotkey_registered_ =
        ::RegisterHotKey(hwnd_, kLiveHotkeyId, hotkey.mods | MOD_NOREPEAT, hotkey.vk) != FALSE;
    if (!live_hotkey_registered_) {
        log::Warn(L"{} is already used by another program", text::FromUtf8(hotkey.label));
    }
}

void EngineSession::OnHotkey(WPARAM id) {
    if (id == static_cast<WPARAM>(kLiveHotkeyId)) {
        controller_.ToggleLive();
        PushAll();
    } else {
        bridge_.HandleHotkey(id);
    }
}

// ---------------------------------------------------------------------------
// microphone page
// ---------------------------------------------------------------------------
void EngineSession::OnVoiceCommand(const app::UiCommand& command, const std::string& json) {
    const std::string& cmd = command.cmd;
    const dsp::VoiceParams current = controller_.voice_params();
    if (cmd == "mic.set") {
        dsp::VoiceParams params = current;
        if (app::ApplyVoiceSettings(json, params)) {
            controller_.SetVoiceParams(params);
        }
    } else if (cmd == "mic.recommended") {
        dsp::VoiceParams params = dsp::VoiceParams::Recommended();
        params.gain_db = current.gain_db;  // depends on the microphone, not on taste
        params.gate_threshold_db = current.gate_threshold_db;
        controller_.SetVoiceParams(params);
    } else if (cmd == "mic.reset") {
        controller_.SetVoiceParams(dsp::VoiceParams{});
    } else if (cmd == "mic.visible" && command.flag) {
        voice_page_open_ = *command.flag;
        UpdateMeters();
    } else if (cmd == "mic.monitor" && command.flag) {
        controller_.voice().SetMonitor(*command.flag);
    } else if (cmd == "mic.openPrivacy") {
        OpenInShell(L"ms-settings:privacy-microphone");
    } else {
        log::Warn(L"Unknown command '{}'", text::FromUtf8(cmd));
    }
}

void EngineSession::UpdateMeters() {
    // The microphone is only open while its level is really on screen.
    const bool voice = ready_ && voice_page_open_ && ui_visible_.value_or(true);
    if (voice != controller_.voice().meter_visible()) {
        controller_.voice().SetMeterVisible(voice, controller_.selected_microphone_id());
        last_meter_.clear();
    }
    if (voice || (ready_ && ui_visible_.value_or(false))) {
        ::SetTimer(hwnd_, kMeterTimer, kMeterMs, nullptr);
    } else {
        ::KillTimer(hwnd_, kMeterTimer);
    }
}

// ---------------------------------------------------------------------------
// pushes
// ---------------------------------------------------------------------------
void EngineSession::OnTimer(WPARAM id) {
    if (id == kMeterTimer) {
        if (ui_visible_.value_or(false)) {
            PushIfChanged(app::SerializeLevelMessage(controller_.ReadLevel()), last_level_);
        }
        PushVoiceMeter();
    } else if (id == kTickTimer) {
        controller_.Tick(::GetTickCount64());
        bridge_.Tick();
        PushAll();
    }
}

void EngineSession::Send(const std::string& json) {
    if (ready_) {
        host_.Emit(json);
    }
}

void EngineSession::PushIfChanged(std::string json, std::string& last) {
    if (ready_ && json != last) {
        last = std::move(json);
        Send(last);
    }
}

void EngineSession::PushAll() {
    if (!ready_) {
        return;
    }
    PushIcons();
    PushIfChanged(app::SerializeStateMessage(controller_.BuildUiState()), last_state_);
    app::UiAppSettings settings;
    settings.live_hotkey = controller_.live_hotkey();
    settings.live_hotkey_failed =
        !settings.live_hotkey.empty() && !live_hotkey_registered_ && !capturing_hotkey_;
    PushIfChanged(app::SerializeAppSettings(settings), last_settings_);
    const app::VoiceController& voice = controller_.voice();
    PushIfChanged(app::SerializeVoiceState(controller_.voice_params(), voice.monitoring(), voice.test_state()),
                  last_voice_);
}

void EngineSession::PushVoiceMeter() {
    if (controller_.voice().meter_visible()) {
        PushIfChanged(app::SerializeVoiceMeter(controller_.voice().ReadMeter(::GetTickCount64())),
                      last_meter_);
    }
}

void EngineSession::PushIcons() {
    std::map<std::string, std::string> batch;
    for (const app::SourceEntry& source : controller_.sources()) {
        const std::string key = text::ToUtf8(source.id);
        if (source.image_path.empty() || !sent_icons_.insert(key).second) {
            continue;
        }
        if (auto url = icons_.DataUrl(source.image_path)) {
            batch.emplace(key, std::move(*url));
        }
    }
    if (!batch.empty()) {
        Send(app::SerializeIconsMessage(batch));
    }
}

// ---------------------------------------------------------------------------
// setup (elevated)
// ---------------------------------------------------------------------------
void EngineSession::RunSetup(SetupAction action, const std::wstring& mic_id, const std::string& strategy) {
    if (setup_running_) {
        return;
    }
    const std::wstring name = controller_.MicrophoneName(mic_id);
    if (name.empty() || !installer::ParseEndpointId(mic_id)) {
        Send(app::SerializeSetupResult(action, text::ToUtf8(mic_id), SetupOutcome::Failed,
                                       "This microphone is not connected. Plug it in and try again."));
        return;
    }
    const bool install = action == SetupAction::Install;
    std::vector<std::wstring> arguments = {install ? L"install" : L"uninstall", L"--endpoint", mic_id,
                                           L"--restart-audio"};
    if (install && strategy == "composite") {
        arguments.insert(arguments.end(), {L"--strategy", L"composite"});
    }
    if (!install && mic_id == controller_.selected_microphone_id()) {
        controller_.SetLive(false);
    }
    setup_running_ = true;
    controller_.SetSetupProgress(true, L"Allow the Windows prompt. Sound pauses for a moment.", false);

    // Nobody waits for this thread: the permission prompt may stay open for as
    // long as the user likes, also after Somike was closed.
    PinModule();
    const SetupJob job{action, mic_id, ShortDeviceName(name), text::ToUtf8(controller_.injector().effect_pack)};
    std::thread([engine = host_.weak_from_this(), owner = owner_, job, arguments] {
        core::ElevatedToolResult result;
        try {
            // ShellExecuteEx (UAC) wants an STA on the calling thread.
            const core::ComInit com(COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE);
            result = core::RunApoCtlElevated(owner, arguments);
        } catch (...) {
            result.hr = E_OUTOFMEMORY;
        }
        if (const auto running = engine.lock()) {
            running->Run([job, result](EngineSession& session) { session.OnSetupFinished(job, result); });
        }
    }).detach();
}

void EngineSession::OnSetupFinished(const SetupJob& job, const core::ElevatedToolResult& result) {
    const bool install = job.action == SetupAction::Install;
    setup_running_ = false;
    if (!result.report.empty()) {
        log::Info(L"somike-apoctl (exit {}):\n{}", result.exit_code, text::FromUtf8(result.report));
    }
    controller_.RefreshNow();

    SetupOutcome outcome = SetupOutcome::Failed;
    std::string message;
    if (result.hr == HRESULT_FROM_WIN32(ERROR_CANCELLED)) {
        outcome = SetupOutcome::Cancelled;
        message = "Nothing was changed. Somike needs the Windows permission once.";
    } else if (FAILED(result.hr)) {
        message = "Could not run the setup helper: " + text::ToUtf8(win32::FormatHResult(result.hr));
    } else if (install && result.exit_code == kExitRefused) {
        outcome = SetupOutcome::Refused;
        message = "This microphone already uses an audio effect from its driver, for example noise "
                  "suppression. Somike can run right after it and keep it working.";
    } else if (result.exit_code != 0 && result.exit_code != kExitRestartPc) {
        message = LastLine(result.report);
        if (message.empty()) {
            message = "Setup failed. The log has the details.";
        }
    } else {
        outcome = SetupOutcome::Ok;
        message = (install ? "Somike is set up on " : "Somike was removed from ") + job.mic_name + ".";
        if (install && !job.effect_pack.empty() && job.mic_id == controller_.selected_microphone_id() &&
            controller_.injector().effect_pack.empty()) {
            message += " " + job.effect_pack + " is off for this microphone until you remove Somike.";
        }
    }
    if (outcome == SetupOutcome::Ok && result.exit_code == kExitRestartPc) {
        message = LastLine(result.report);
    }
    const bool failed = outcome == SetupOutcome::Failed;
    const bool restart_pc = SUCCEEDED(result.hr) && (result.exit_code == kExitRestartPc ||
                                                     result.exit_code == kExitFailedRestartPc);
    controller_.SetSetupProgress(false, failed ? text::FromUtf8(message) : std::wstring{}, failed);
    PushAll();  // the state first, so the UI shows the result on the right page
    Send(app::SerializeSetupResult(job.action, text::ToUtf8(job.mic_id), outcome, message, restart_pc));
}

}  // namespace somike::engine
