#include "app_state.h"

#include "json_util.h"

namespace somike::app {

using nlohmann::json;

namespace {

const char* ToString(LivePhase phase) {
    switch (phase) {
        case LivePhase::Live:
            return "live";
        case LivePhase::Waiting:
            return "waiting";
        case LivePhase::Error:
            return "error";
        case LivePhase::Off:
            break;
    }
    return "off";
}

const char* ToString(SetupOutcome outcome) {
    switch (outcome) {
        case SetupOutcome::Ok:
            return "ok";
        case SetupOutcome::Cancelled:
            return "cancelled";
        case SetupOutcome::Refused:
            return "refused";
        case SetupOutcome::Failed:
            break;
    }
    return "failed";
}

}  // namespace

std::string SerializeStateMessage(const UiState& s) {
    json sources = json::array();
    for (const UiSource& source : s.sources) {
        sources.push_back({{"id", source.id},
                           {"name", source.name},
                           {"iconKey", source.icon_key},
                           {"running", source.running},
                           {"active", source.active},
                           {"system", source.system},
                           {"voiceChat", source.voice_chat}});
    }
    json mics = json::array();
    for (const UiMic& mic : s.mics) {
        mics.push_back({{"id", mic.id}, {"name", mic.name}, {"isDefault", mic.is_default}, {"installed", mic.installed}});
    }
    const json state = {
        {"view", s.setup_view ? "setup" : "main"},
        {"setup", {{"busy", s.setup_busy}, {"message", s.setup_message}, {"error", s.setup_error}}},
        {"mics", std::move(mics)},
        {"micId", s.mic_id},
        {"micMutedInWindows", s.mic_muted_in_windows},
        {"micMuteInDevice", s.mic_mute_in_device},
        {"injector",
         {{"installed", s.installed},
          {"enhancementsOff", s.enhancements_off},
          {"needsUpdate", s.needs_update},
          {"micInUse", s.mic_in_use},
          {"notRunning", s.not_running},
          {"effectPack", s.effect_pack}}},
        {"sources", std::move(sources)},
        {"sourceId", s.source_id},
        {"live", {{"on", s.live_on}, {"phase", ToString(s.live_phase)}, {"message", s.live_message}}},
        {"gain", Rounded(s.gain, 0.01)},
        {"muteMic", s.mute_mic},
    };
    return Dump({{"type", "state"}, {"state", state}});
}

std::string SerializeIconsMessage(const std::map<std::string, std::string>& icons) {
    return Dump({{"type", "icons"}, {"icons", icons}});
}

std::string SerializeToastMessage(std::string_view text, bool error) {
    return Dump({{"type", "toast"}, {"text", std::string(text)}, {"tone", error ? "err" : "info"}});
}

std::string SerializeLevelMessage(float level) {
    return Dump({{"type", "level"}, {"value", Rounded(level, 0.01)}});
}

std::string SerializeAppSettings(const UiAppSettings& s) {
    return Dump({{"type", "app.settings"},
                 {"settings",
                  {{"liveHotkey", HotkeyJson(s.live_hotkey)},
                   {"liveHotkeyFailed", s.live_hotkey_failed}}}});
}

std::optional<core::Hotkey> ParseLiveHotkey(std::string_view text) {
    const json value = json::parse(text, nullptr, /*allow_exceptions=*/false);
    const auto hotkey = value.find("liveHotkey");
    return hotkey != value.end() && hotkey->is_object() ? std::optional(HotkeyFrom(*hotkey)) : std::nullopt;
}

std::string ParseStrategy(std::string_view text) {
    return GetString(json::parse(text, nullptr, /*allow_exceptions=*/false), "strategy");
}

std::string SerializePreflight(const SetupPreflight& p) {
    return Dump({{"type", "setup.preflight"},
                 {"usingMic", p.using_mic},
                 {"playing", p.playing},
                 {"effectPack", p.effect_pack},
                 {"enhancementsOff", p.enhancements_off},
                 {"driverEffect", p.driver_effect}});
}

std::string SerializeSetupResult(SetupAction action, std::string_view mic_id, SetupOutcome outcome,
                                 std::string_view message, bool restart_pc) {
    return Dump({{"type", "setup.result"},
                 {"action", action == SetupAction::Install ? "install" : "uninstall"},
                 {"id", std::string(mic_id)},
                 {"outcome", ToString(outcome)},
                 {"message", std::string(message)},
                 {"restartPc", restart_pc}});
}

std::string SerializeVoiceState(const dsp::VoiceParams& p, bool monitoring, MicTestState test) {
    const char* state = "off";
    switch (test) {
        case MicTestState::Running:
            state = "running";
            break;
        case MicTestState::NoAccess:
            state = "noaccess";
            break;
        case MicTestState::Failed:
            state = "failed";
            break;
        case MicTestState::Off:
            break;
    }
    return Dump({{"type", "mic.state"},
                 {"settings",
                  {{"gainDb", Rounded(p.gain_db, 0.5)},
                   {"highPass", p.high_pass},
                   {"noiseSuppression", p.noise_suppression},
                   {"suppression", Rounded(p.suppression, 0.01)},
                   {"gate", p.gate},
                   {"gateDb", Rounded(p.gate_threshold_db, 0.5)},
                   {"compressor", p.compressor},
                   {"limiter", p.limiter}}},
                 {"monitor", monitoring},
                 {"test", state}});
}

std::string SerializeVoiceMeter(const UiVoiceMeter& m) {
    return Dump({{"type", "mic.meter"},
                 {"live", m.live},
                 {"effect", m.from_effect},
                 {"effectMissing", m.effect_missing},
                 {"level", Rounded(m.level_db, 0.1)},
                 {"output", Rounded(m.output_db, 0.1)},
                 {"reduction", Rounded(m.reduction_db, 0.1)},
                 {"speech", Rounded(m.speech, 0.01)},
                 {"gateOpen", m.gate_open},
                 {"suppressing", m.suppressing}});
}

bool ApplyVoiceSettings(std::string_view text, dsp::VoiceParams& params) {
    const json value = json::parse(text, nullptr, /*allow_exceptions=*/false);
    if (!value.is_object()) {
        return false;
    }
    const auto settings = value.find("settings");
    if (settings == value.end() || !settings->is_object()) {
        return false;
    }
    const auto number = [&](const char* key, float& target) {
        if (const auto it = settings->find(key); it != settings->end() && it->is_number()) {
            target = it->get<float>();
        }
    };
    const auto flag = [&](const char* key, bool& target) {
        if (const auto it = settings->find(key); it != settings->end() && it->is_boolean()) {
            target = it->get<bool>();
        }
    };
    dsp::VoiceParams next = params;
    number("gainDb", next.gain_db);
    flag("highPass", next.high_pass);
    flag("noiseSuppression", next.noise_suppression);
    number("suppression", next.suppression);
    flag("gate", next.gate);
    number("gateDb", next.gate_threshold_db);
    flag("compressor", next.compressor);
    flag("limiter", next.limiter);
    params = dsp::SanitizeVoiceParams(next);
    return true;
}

std::optional<UiCommand> ParseCommand(std::string_view text) {
    const json value = json::parse(text, nullptr, /*allow_exceptions=*/false);
    if (!value.is_object()) {
        return std::nullopt;
    }
    const auto cmd = value.find("cmd");
    if (cmd == value.end() || !cmd->is_string()) {
        return std::nullopt;
    }
    UiCommand command;
    command.cmd = cmd->get<std::string>();
    command.id = GetString(value, "id");
    command.number = GetNumber(value, "value");
    command.flag = GetBool(value, "value");
    command.hwnd = GetNumber(value, "hwnd");
    return command;
}

}  // namespace somike::app
