#include "soundboard_bridge.h"

#include <shellapi.h>

#include <algorithm>
#include <format>

#include "app_controller.h"
#include "app_state.h"
#include "json_util.h"
#include "somike/common/log.h"
#include "somike/common/strings.h"

namespace somike::app {

using nlohmann::json;

namespace {

constexpr int kHotkeyBase = 0x2000;  // the live hotkey uses id 1
constexpr int kHotkeyLimit = kHotkeyBase + static_cast<int>(kMaxSounds) + 1;

}  // namespace

SoundboardBridge::SoundboardBridge(AppController& controller, std::function<void(const std::string&)> post_json)
    : controller_(controller), soundboard_(controller.soundboard()), post_json_(std::move(post_json)) {
    soundboard_.SetListener(this);
}

SoundboardBridge::~SoundboardBridge() {
    soundboard_.SetListener(nullptr);
    soundboard_.SetWakeCallback(nullptr);
}

void SoundboardBridge::Attach(HWND hwnd) {
    hwnd_ = hwnd;
    ApplyHotkeys();
}

void SoundboardBridge::Detach() {
    soundboard_.SetWakeCallback(nullptr);
    UnregisterHotkeys();
    hwnd_ = nullptr;
    ui_ready_ = false;
}

void SoundboardBridge::OnUiReady() {
    ui_ready_ = true;
    pushed_library_.reset();
    last_playing_.clear();
    ApplyHotkeys();
    PushLibrary(true);
    PushPlaying(true);
}

void SoundboardBridge::Post(const std::string& json_text) {
    if (ui_ready_ && post_json_) {
        post_json_(json_text);
    }
}

void SoundboardBridge::Refresh() {
    ApplyHotkeys();
    PushLibrary(false);
    PushPlaying(false);
}

void SoundboardBridge::OnWake() {
    soundboard_.Poll();
    Refresh();
}

void SoundboardBridge::Tick() { Refresh(); }

// ---------------------------------------------------------------------------
// commands
// ---------------------------------------------------------------------------
void SoundboardBridge::HandleCommand(const std::string& cmd, const std::string& json_text) {
    const json message = json::parse(json_text, nullptr, /*allow_exceptions=*/false);
    if (!message.is_object()) {
        return;
    }
    const std::string id = GetString(message, "id");

    if (cmd == "sb.play") {
        soundboard_.Play(id);
    } else if (cmd == "sb.stop") {
        soundboard_.Stop(id);
    } else if (cmd == "sb.stopAll") {
        soundboard_.StopAll();
    } else if (cmd == "sb.test") {
        soundboard_.Test(id);
    } else if (cmd == "sb.import") {
        std::vector<std::wstring> paths;
        if (const auto it = message.find("paths"); it != message.end() && it->is_array()) {
            for (const json& path : *it) {
                if (path.is_string()) {
                    paths.push_back(text::FromUtf8(path.get<std::string>()));
                }
            }
        }
        soundboard_.Import(paths);
    } else if (cmd == "sb.rename") {
        soundboard_.Rename(id, GetString(message, "value"));
    } else if (cmd == "sb.look") {
        soundboard_.SetLook(id, GetString(message, "emoji"), GetString(message, "color"));
    } else if (cmd == "sb.volume") {
        if (const auto value = GetNumber(message, "value")) {
            soundboard_.SetVolume(id, static_cast<float>(*value));
        }
    } else if (cmd == "sb.remove") {
        soundboard_.Remove(id);
    } else if (cmd == "sb.move") {
        if (const auto index = GetNumber(message, "index"); index && *index >= 0) {
            soundboard_.Move(id, static_cast<std::size_t>(*index));
        }
    } else if (cmd == "sb.hotkey") {
        const Hotkey hotkey = HotkeyFrom(message);
        const std::string error = id.empty() ? soundboard_.SetStopHotkey(hotkey) : soundboard_.SetHotkey(id, hotkey);
        if (!error.empty()) {
            OnSoundboardToast(error, true);
        }
    } else if (cmd == "sb.settings") {
        if (const auto v = GetNumber(message, "micVolume")) {
            soundboard_.SetMicVolume(static_cast<float>(*v));
        }
        if (const auto v = GetBool(message, "monitor")) {
            soundboard_.SetMonitor(*v);
        }
        if (const auto v = GetNumber(message, "monitorVolume")) {
            soundboard_.SetMonitorVolume(static_cast<float>(*v));
        }
    } else if (cmd == "sb.search") {
        const auto page = GetNumber(message, "page").value_or(1.0);
        soundboard_.Search(GetString(message, "query"),
                           static_cast<std::uint32_t>(std::clamp(page, 1.0, static_cast<double>(kCatalogMaxPage))));
    } else if (cmd == "sb.preview") {
        soundboard_.PreviewOnline(id);
    } else if (cmd == "sb.add") {
        soundboard_.AddOnline(id);
    } else if (cmd == "sb.openFolder") {
        // The trailing backslash keeps "sounds.exe" or the like from being started instead.
        ::ShellExecuteW(nullptr, L"open", (soundboard_.sounds_directory() + L"\\").c_str(), nullptr, nullptr,
                        SW_SHOWNORMAL);
    } else if (cmd == "sb.openLink") {
        const std::string url = GetString(message, "url");
        if (IsAllowedLinkUrl(url)) {
            ::ShellExecuteW(nullptr, L"open", text::FromUtf8(url).c_str(), nullptr, nullptr, SW_SHOWNORMAL);
        }
    } else {
        log::Warn(L"Unknown soundboard command '{}'", text::FromUtf8(cmd));
        return;
    }
    Refresh();
}

// ---------------------------------------------------------------------------
// hotkeys
// ---------------------------------------------------------------------------
void SoundboardBridge::SetCapturing(bool capturing) {
    capturing_ = capturing;
    Refresh();
}

void SoundboardBridge::RetryHotkeys() {
    if (!hotkey_failed_.empty()) {
        applied_hotkeys_ = "retry";
        Refresh();
    }
}

void SoundboardBridge::UnregisterHotkeys() {
    if (hwnd_ != nullptr) {
        for (const auto& [hotkey_id, sound] : registered_) {
            ::UnregisterHotKey(hwnd_, hotkey_id);
        }
    }
    registered_.clear();
}

void SoundboardBridge::ApplyHotkeys() {
    const SoundLibrary& library = soundboard_.library();
    // Re-register only when the assignments change.
    std::string signature = capturing_ ? "capture;" : "";
    const auto sign = [&](const std::string& id, const Hotkey& key) {
        if (!key.empty()) {
            signature += std::format("{}={}:{};", id, key.vk, key.mods);
        }
    };
    sign("", library.settings.stop_hotkey);
    for (const SoundEntry& sound : library.sounds) {
        sign(sound.id, sound.hotkey);
    }
    if (signature == applied_hotkeys_ && hwnd_ != nullptr) {
        return;
    }
    UnregisterHotkeys();
    hotkey_failed_.clear();
    ++hotkeys_generation_;
    applied_hotkeys_ = signature;
    if (hwnd_ == nullptr || capturing_) {
        return;  // while the UI records a new hotkey, the old ones must not fire
    }

    int next = kHotkeyBase;
    const auto add = [&](const std::string& id, const Hotkey& key) {
        if (key.empty() || next >= kHotkeyLimit) {
            return;
        }
        if (::RegisterHotKey(hwnd_, next, key.mods | MOD_NOREPEAT, key.vk)) {
            registered_.emplace_back(next, id);
            ++next;
        } else {
            hotkey_failed_.insert(id);
            log::Warn(L"Hotkey {} is already used by another program", text::FromUtf8(key.label));
        }
    };
    add("", library.settings.stop_hotkey);
    for (const SoundEntry& sound : library.sounds) {
        add(sound.id, sound.hotkey);
    }
}

bool SoundboardBridge::HandleHotkey(WPARAM id) {
    const auto it = std::find_if(registered_.begin(), registered_.end(),
                                 [&](const auto& entry) { return static_cast<WPARAM>(entry.first) == id; });
    if (it == registered_.end()) {
        return false;
    }
    if (it->second.empty()) {
        soundboard_.StopAll();
    } else {
        soundboard_.Play(it->second);
    }
    PushPlaying(false);
    return true;
}

// ---------------------------------------------------------------------------
// pushes
// ---------------------------------------------------------------------------
void SoundboardBridge::PushLibrary(bool force) {
    if (!ui_ready_) {
        return;
    }
    const LibraryStamp stamp{soundboard_.revision(), hotkeys_generation_, controller_.mic_ready()};
    if (!force && pushed_library_ == stamp) {
        return;  // nothing the message is built from changed
    }
    pushed_library_ = stamp;
    const SoundLibrary& library = soundboard_.library();
    json sounds = json::array();
    for (const SoundEntry& s : library.sounds) {
        json credit = nullptr;
        if (s.credit) {
            credit = {{"title", s.credit->title},
                      {"creator", s.credit->creator},
                      {"license", s.credit->license},
                      {"url", IsAllowedLinkUrl(s.credit->url) ? s.credit->url : std::string{}}};
        }
        sounds.push_back({{"id", s.id},
                          {"name", s.name},
                          {"emoji", s.emoji},
                          {"color", s.color},
                          {"volume", Rounded(s.volume, 0.01)},
                          {"durationMs", s.duration_ms},
                          {"hotkey", HotkeyJson(s.hotkey)},
                          {"hotkeyFailed", hotkey_failed_.contains(s.id)},
                          {"broken", soundboard_.IsBroken(s.id)},
                          {"credit", std::move(credit)}});
    }
    const SoundboardSettings& st = library.settings;
    const json message = {
        {"type", "sb.library"},
        {"library",
         {{"ready", controller_.mic_ready()},
          {"settings",
           {{"micVolume", Rounded(st.mic_volume, 0.01)},
            {"monitor", st.monitor},
            {"monitorVolume", Rounded(st.monitor_volume, 0.01)},
            {"stopHotkey", HotkeyJson(st.stop_hotkey)},
            {"stopHotkeyFailed", hotkey_failed_.contains("")}}},
          {"sounds", std::move(sounds)}}},
    };
    Post(Dump(message));
}

void SoundboardBridge::PushPlaying(bool force) {
    if (!ui_ready_) {
        return;
    }
    json playing = json::array();
    for (const PlayingSound& p : soundboard_.Playing()) {
        playing.push_back({{"id", p.id}, {"pos", p.position_ms}, {"len", p.length_ms}});
    }
    json loading = json::array();
    for (const SoundEntry& s : soundboard_.library().sounds) {
        if (soundboard_.IsLoading(s.id)) {
            loading.push_back(s.id);
        }
    }
    std::string text = Dump({{"type", "sb.playing"}, {"playing", std::move(playing)}, {"loading", std::move(loading)}});
    if (!force && text == last_playing_) {
        return;
    }
    last_playing_ = text;
    Post(last_playing_);
}

// ---------------------------------------------------------------------------
// SoundboardListener
// ---------------------------------------------------------------------------
void SoundboardBridge::OnSoundboardToast(const std::string& text, bool error) {
    Post(SerializeToastMessage(text, error));
}

void SoundboardBridge::OnSearchResults(const SearchResults& results) {
    json items = json::array();
    std::uint32_t page_count = 0;
    std::uint32_t total = 0;
    if (results.page_data) {
        page_count = results.page_data->page_count;
        total = results.page_data->result_count;
        for (const CatalogItem& item : results.page_data->items) {
            items.push_back({{"id", item.id},
                             {"title", NameFromTitle(item.title)},
                             {"creator", item.creator},
                             {"license", item.license},
                             {"source", item.source},
                             {"url", item.landing_url},
                             {"durationMs", item.duration_ms},
                             {"state", ToString(soundboard_.OnlineStateOf(item))}});
        }
    }
    Post(Dump({{"type", "sb.results"},
               {"query", results.query},
               {"page", results.page},
               {"pageCount", page_count},
               {"total", total},
               {"error", results.error},
               {"warning", results.warning},
               {"items", std::move(items)}}));
}

void SoundboardBridge::OnOnlineState(const std::string& item_id, OnlineState state) {
    Post(Dump({{"type", "sb.online"}, {"id", item_id}, {"state", ToString(state)}}));
}

}  // namespace somike::app
