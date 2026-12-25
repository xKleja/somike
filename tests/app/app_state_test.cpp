// The JSON contract between the engine and the UI (docs/engine-contract.md).
#include "app_state.h"

#include <gtest/gtest.h>
#include <nlohmann/json.hpp>

namespace somike::app {
namespace {

using nlohmann::json;

UiState SampleState() {
    UiState s;
    s.installed = true;
    s.mics = {{"{0.0.1.00000000}.{abc}", "Mikrofon (Corsair HS80)", true, true},
              {"{0.0.1.00000000}.{def}", "Webcam", false, false}};
    s.mic_id = "{0.0.1.00000000}.{abc}";
    s.sources = {{"spotify.exe", "Spotify", "spotify.exe", true, true, false, false},
                 {"system", "All system audio", "", true, true, true, true}};
    s.source_id = "spotify.exe";
    s.live_on = true;
    s.live_phase = LivePhase::Waiting;
    s.effect_pack = "Voice Clarity";
    s.gain = 1.25f;
    return s;
}

TEST(AppState, StateMessageMatchesTheUiContract) {
    const json message = json::parse(SerializeStateMessage(SampleState()));
    ASSERT_EQ(message["type"], "state");
    const json& s = message["state"];
    EXPECT_EQ(s["view"], "main");
    EXPECT_EQ(s["micId"], "{0.0.1.00000000}.{abc}");
    EXPECT_EQ(s["mics"][0]["isDefault"], true);
    EXPECT_EQ(s["mics"][0]["installed"], true);
    EXPECT_EQ(s["mics"][1]["installed"], false);
    EXPECT_EQ(s["injector"]["installed"], true);
    EXPECT_EQ(s["injector"]["needsUpdate"], false);
    EXPECT_EQ(s["injector"]["notRunning"], false);
    EXPECT_EQ(s["sources"][0]["id"], "spotify.exe");
    EXPECT_EQ(s["sources"][0]["iconKey"], "spotify.exe");
    EXPECT_EQ(s["sources"][1]["system"], true);
    EXPECT_EQ(s["sourceId"], "spotify.exe");
    EXPECT_EQ(s["live"]["on"], true);
    EXPECT_EQ(s["live"]["phase"], "waiting");
    EXPECT_EQ(s["injector"]["effectPack"], "Voice Clarity");
    EXPECT_EQ(s["sources"][0]["voiceChat"], false);
    EXPECT_EQ(s["sources"][1]["voiceChat"], true);
    EXPECT_FALSE(s.contains("level"));  // its own message: it changes all the time
    EXPECT_DOUBLE_EQ(s["gain"].get<double>(), 1.25);
    for (const char* key : {"setup", "micMutedInWindows", "micMuteInDevice", "muteMic"}) {
        EXPECT_TRUE(s.contains(key)) << key;
    }
}

TEST(AppState, SetupViewIsReported) {
    UiState s = SampleState();
    s.setup_view = true;
    s.setup_busy = true;
    s.setup_message = "Allow the Windows prompt";
    const json state = json::parse(SerializeStateMessage(s))["state"];
    EXPECT_EQ(state["view"], "setup");
    EXPECT_EQ(state["setup"]["busy"], true);
    EXPECT_EQ(state["setup"]["message"], "Allow the Windows prompt");
}

TEST(AppState, IdenticalStatesSerializeIdentically) {
    UiState a = SampleState();
    UiState b = SampleState();
    b.gain = 1.2501f;  // differs only below the published precision
    EXPECT_EQ(SerializeStateMessage(a), SerializeStateMessage(b));
}

TEST(AppState, InvalidUtf8DoesNotThrow) {
    UiState s = SampleState();
    s.sources[0].name = "Bad \xC3";
    EXPECT_NO_THROW(static_cast<void>(SerializeStateMessage(s)));
}

TEST(AppState, IconsAndToastMessages) {
    const json icons = json::parse(SerializeIconsMessage({{"spotify.exe", "data:image/png;base64,AA=="}}));
    EXPECT_EQ(icons["type"], "icons");
    EXPECT_EQ(icons["icons"]["spotify.exe"], "data:image/png;base64,AA==");

    const json toast = json::parse(SerializeToastMessage("Connected", true));
    EXPECT_EQ(toast["type"], "toast");
    EXPECT_EQ(toast["text"], "Connected");
    EXPECT_EQ(toast["tone"], "err");
}

TEST(AppState, LevelAndAppSettingsMessages) {
    const json level = json::parse(SerializeLevelMessage(0.123456f));
    EXPECT_EQ(level["type"], "level");
    EXPECT_DOUBLE_EQ(level["value"].get<double>(), 0.12);

    const json message = json::parse(SerializeAppSettings({{'M', 3, "Ctrl+Alt+M"}, true}));
    EXPECT_EQ(message["type"], "app.settings");
    EXPECT_EQ(message["settings"]["liveHotkey"], (json{{"vk", 77}, {"mods", 3}, {"label", "Ctrl+Alt+M"}}));
    EXPECT_EQ(message["settings"]["liveHotkeyFailed"], true);
}

TEST(AppState, SetupMessages) {
    SetupPreflight preflight;
    preflight.using_mic = {"Discord"};
    preflight.playing = {"Spotify", "Google Chrome"};
    preflight.effect_pack = "Voice Clarity";
    preflight.enhancements_off = true;
    const json check = json::parse(SerializePreflight(preflight));
    EXPECT_EQ(check["type"], "setup.preflight");
    EXPECT_EQ(check["usingMic"], json::array({"Discord"}));
    EXPECT_EQ(check["playing"].size(), 2u);
    EXPECT_EQ(check["effectPack"], "Voice Clarity");
    EXPECT_EQ(check["enhancementsOff"], true);
    EXPECT_EQ(check["driverEffect"], false);

    const json result = json::parse(SerializeSetupResult(SetupAction::Install, "{mic}", SetupOutcome::Refused, "why"));
    EXPECT_EQ(result["type"], "setup.result");
    EXPECT_EQ(result["action"], "install");
    EXPECT_EQ(result["id"], "{mic}");
    EXPECT_EQ(result["outcome"], "refused");
    EXPECT_EQ(result["message"], "why");
    EXPECT_EQ(result["restartPc"], false);
}

TEST(AppState, ParsesTheLiveHotkeyAndTheStrategy) {
    const auto hotkey = ParseLiveHotkey(R"({"cmd":"app.set","liveHotkey":{"vk":120,"mods":2,"label":"Ctrl+F9"}})");
    ASSERT_TRUE(hotkey);
    EXPECT_EQ(*hotkey, (core::Hotkey{120, 2, "Ctrl+F9"}));
    const auto cleared = ParseLiveHotkey(R"({"liveHotkey":{"vk":0}})");
    ASSERT_TRUE(cleared);
    EXPECT_TRUE(cleared->empty());
    EXPECT_FALSE(ParseLiveHotkey(R"({"cmd":"app.set"})"));
    EXPECT_FALSE(ParseLiveHotkey(R"({"liveHotkey":5})"));
    EXPECT_FALSE(ParseLiveHotkey("nonsense"));

    EXPECT_EQ(ParseStrategy(R"({"cmd":"setup","strategy":"composite"})"), "composite");
    EXPECT_EQ(ParseStrategy(R"({"cmd":"setup"})"), "");
    EXPECT_EQ(ParseStrategy("[]"), "");
}

TEST(AppState, ParsesCommands) {
    const auto select = ParseCommand(R"({"cmd":"selectSource","id":"spotify.exe"})");
    ASSERT_TRUE(select);
    EXPECT_EQ(select->cmd, "selectSource");
    EXPECT_EQ(select->id, "spotify.exe");

    const auto gain = ParseCommand(R"({"cmd":"setGain","value":1.5})");
    ASSERT_TRUE(gain && gain->number);
    EXPECT_DOUBLE_EQ(*gain->number, 1.5);

    const auto mute = ParseCommand(R"({"cmd":"setMuteMic","value":true})");
    ASSERT_TRUE(mute && mute->flag);
    EXPECT_TRUE(*mute->flag);

    const auto bare = ParseCommand(R"({"cmd":"toggleLive"})");
    ASSERT_TRUE(bare);
    EXPECT_FALSE(bare->number);
    EXPECT_FALSE(bare->flag);
}

TEST(AppState, RejectsMalformedCommands) {
    EXPECT_FALSE(ParseCommand("not json"));
    EXPECT_FALSE(ParseCommand("[1,2]"));
    EXPECT_FALSE(ParseCommand(R"({"id":"x"})"));
    EXPECT_FALSE(ParseCommand(R"({"cmd":5})"));
    const auto wrong_type = ParseCommand(R"({"cmd":"setGain","value":"loud"})");
    ASSERT_TRUE(wrong_type);
    EXPECT_FALSE(wrong_type->number);
}

TEST(AppState, VoiceStateMatchesTheUiContract) {
    dsp::VoiceParams params = dsp::VoiceParams::Recommended();
    params.gain_db = 4.5f;
    params.gate_threshold_db = -42.0f;
    const json message = json::parse(SerializeVoiceState(params, true, MicTestState::NoAccess));
    EXPECT_EQ(message["type"], "mic.state");
    EXPECT_EQ(message["settings"]["gainDb"], 4.5);
    EXPECT_EQ(message["settings"]["highPass"], true);
    EXPECT_EQ(message["settings"]["noiseSuppression"], true);
    EXPECT_EQ(message["settings"]["suppression"], 1.0);
    EXPECT_EQ(message["settings"]["gate"], false);
    EXPECT_EQ(message["settings"]["gateDb"], -42.0);
    EXPECT_EQ(message["settings"]["compressor"], true);
    EXPECT_EQ(message["settings"]["limiter"], true);
    EXPECT_EQ(message["monitor"], true);
    EXPECT_EQ(message["test"], "noaccess");
}

TEST(AppState, VoiceMeterMatchesTheUiContract) {
    UiVoiceMeter meter;
    meter.live = true;
    meter.from_effect = true;
    meter.level_db = -23.46f;
    meter.gate_open = false;
    meter.suppressing = true;
    const json message = json::parse(SerializeVoiceMeter(meter));
    EXPECT_EQ(message["type"], "mic.meter");
    EXPECT_EQ(message["live"], true);
    EXPECT_EQ(message["effect"], true);
    EXPECT_EQ(message["effectMissing"], false);
    EXPECT_NEAR(message["level"].get<double>(), -23.5, 1e-6);
    EXPECT_EQ(message["gateOpen"], false);
    EXPECT_EQ(message["suppressing"], true);
}

TEST(AppState, VoiceSettingsChangeOnlyTheGivenFields) {
    dsp::VoiceParams params;
    params.gate_threshold_db = -42.0f;
    ASSERT_TRUE(ApplyVoiceSettings(R"({"cmd":"mic.set","settings":{"gainDb":6,"noiseSuppression":true}})", params));
    EXPECT_FLOAT_EQ(params.gain_db, 6.0f);
    EXPECT_TRUE(params.noise_suppression);
    EXPECT_FLOAT_EQ(params.gate_threshold_db, -42.0f);
    EXPECT_TRUE(params.limiter);
}

TEST(AppState, VoiceSettingsIgnoreWrongTypesAndClamp) {
    dsp::VoiceParams params;
    ASSERT_TRUE(ApplyVoiceSettings(
        R"({"cmd":"mic.set","settings":{"gainDb":500,"gate":"yes","suppression":null}})", params));
    EXPECT_FLOAT_EQ(params.gain_db, dsp::kVoiceMaxGainDb);
    EXPECT_FALSE(params.gate);
    EXPECT_FLOAT_EQ(params.suppression, 1.0f);

    const dsp::VoiceParams before = params;
    EXPECT_FALSE(ApplyVoiceSettings("not json", params));
    EXPECT_FALSE(ApplyVoiceSettings(R"({"cmd":"mic.set"})", params));
    EXPECT_FALSE(ApplyVoiceSettings(R"({"cmd":"mic.set","settings":3})", params));
    EXPECT_EQ(params, before);
}

}  // namespace
}  // namespace somike::app
