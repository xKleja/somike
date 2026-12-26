#include "app_controller.h"

#include <algorithm>
#include <format>
#include <iterator>

#include "somike/common/hresult.h"
#include "somike/common/log.h"
#include "somike/common/strings.h"
#include "somike/core/audio_sessions.h"
#include "somike/core/process_tree.h"
#include "somike/installer/endpoint_id.h"
#include "somike/installer/fx_config.h"
#include "somike/installer/install_plan.h"

namespace somike::app {

namespace {

constexpr float kMaxInjectGain = 2.0f;
constexpr int kUnansweredLimit = 5;
constexpr std::uint64_t kSourcesIntervalMs = 1500;
constexpr std::uint64_t kStatusIntervalMs = 1000;
constexpr std::uint64_t kMicsIntervalMs = 5000;
constexpr std::uint64_t kIdleFactor = 6;  // nobody is looking and nothing is live
constexpr std::uint64_t kRetryDelayMs[] = {2000, 2000, 5000, 10000};
constexpr std::uint64_t kSaveDelayMs = 1500;

std::wstring Lower(std::wstring value) {
    if (!value.empty()) {
        ::CharLowerBuffW(value.data(), static_cast<DWORD>(value.size()));
    }
    return value;
}

std::string U8(const std::wstring& value) { return text::ToUtf8(value); }

// Sound of helper programs counts for the app behind them; helpers without one are left out.
std::vector<core::AudioSource> ByApp(std::vector<core::AudioSource> sessions,
                                     const std::vector<core::ProcessEntry>& processes) {
    std::vector<core::AudioSource> result;
    for (core::AudioSource& session : sessions) {
        core::HostApp host = core::FindHostApp(processes, session.process_id);
        if (host.pid == 0) {
            continue;
        }
        if (!host.executable.empty() && Lower(host.executable) != Lower(session.executable)) {
            session.image_path = core::ProcessImagePath(host.pid);
            session.executable = std::move(host.executable);
        }
        session.process_id = host.pid;
        result.push_back(std::move(session));
    }
    return result;
}

bool FileExists(const std::wstring& path) {
    return ::GetFileAttributesW(path.c_str()) != INVALID_FILE_ATTRIBUTES;
}

std::wstring DescribeRouteError(HRESULT hr, const std::wstring& source) {
    if (hr == HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND) ||
        hr == HRESULT_FROM_WIN32(ERROR_PATH_NOT_FOUND)) {
        return L"Somike is not set up on a microphone yet";
    }
    if (hr == E_ACCESSDENIED) {
        return L"Windows denied access to the audio of " + source;
    }
    return std::format(L"Could not capture {} ({}), retrying", source, win32::FormatHResult(hr));
}

}  // namespace

AppController::AppController(std::wstring settings_path, std::wstring soundboard_directory)
    : settings_path_(std::move(settings_path)),
      settings_(core::LoadSettings(settings_path_)),
      soundboard_(std::move(soundboard_directory), router_) {
    // Empty: nothing was ever chosen. It never turns into "all system audio" by itself.
    source_id_ = Lower(settings_.source_executable);
    soundboard_.SetReservedHotkey(settings_.live_hotkey);
    RefreshMicrophones();
    RefreshSources();
    RefreshInjector();
    outdated_ = core::InstallationOutdated();
    voice_.Apply(settings_.voice);
    if (source_id_.empty()) {
        // Nothing chosen yet: preselect whatever is playing right now.
        const auto playing = std::find_if(sources_.begin(), sources_.end(),
                                          [](const SourceEntry& s) { return !s.system && s.active; });
        if (playing != sources_.end()) {
            SelectSource(playing->id);
        }
    }
}

AppController::~AppController() {
    router_.Stop();
    SaveSettings();
}

// ---------------------------------------------------------------------------
// periodic work
// ---------------------------------------------------------------------------
void AppController::Tick(std::uint64_t now_ms) {
    router_.KeepAlive();
    const std::uint64_t factor = visible_ || live_requested_ ? 1 : kIdleFactor;
    if (now_ms >= next_mics_ms_) {
        RefreshMicrophones();
        next_mics_ms_ = now_ms + kMicsIntervalMs * factor;
    }
    if (now_ms >= next_sources_ms_) {
        RefreshSources();
        next_sources_ms_ = now_ms + kSourcesIntervalMs * factor;
    }
    if (now_ms >= next_status_ms_) {
        RefreshInjector();
        next_status_ms_ = now_ms + kStatusIntervalMs * factor;
    }
    UpdateRoute(now_ms);
    soundboard_.Tick(now_ms);
    voice_.Tick(now_ms, settings_.voice, mic_id_);

    if (settings_dirty_ && now_ms >= next_save_ms_) {
        SaveSettings();
    }
}

void AppController::SetVisible(bool visible) {
    if (visible && !visible_) {
        next_mics_ms_ = next_sources_ms_ = next_status_ms_ = 0;  // the next tick refreshes everything
    }
    visible_ = visible;
}

void AppController::RefreshNow() {
    RefreshMicrophones();
    RefreshSources();
    RefreshInjector();
    outdated_ = core::InstallationOutdated();
    voice_.RetrySoon();
    next_retry_ms_ = 0;
    UpdateRoute(::GetTickCount64());
}

void AppController::RefreshSources() {
    const std::vector<core::ProcessEntry> processes = core::SnapshotProcesses();
    const std::vector<core::AudioSource> audio = ByApp(core::EnumerateAudioSources(), processes);

    std::vector<SourceEntry> apps;
    for (const core::AudioSource& session : audio) {
        const std::wstring id = Lower(session.executable);
        const auto existing = std::find_if(apps.begin(), apps.end(),
                                           [&](const SourceEntry& e) { return e.id == id; });
        if (existing == apps.end()) {
            SourceEntry entry;
            entry.id = id;
            entry.executable = session.executable;
            entry.image_path = session.image_path;
            entry.name = CachedFriendlyName(session.image_path, session.executable);
            entry.root_pid = session.process_id;
            entry.running = true;
            entry.active = session.active;
            entry.voice_chat = core::IsVoiceChatApp(session.executable);
            apps.push_back(std::move(entry));
        } else if (session.active && !existing->active) {
            existing->active = true;
            existing->root_pid = session.process_id;
        }
    }

    // Apps only have an audio session while (or after) they play, and a paused
    // app loses it when Windows Audio restarts. So: apps seen earlier stay
    // listed while they still run. The apps the user chose lately are always
    // listed, running or not, so the choice is never lost and the route can
    // attach as soon as the app starts.
    std::vector<std::wstring> extra_ids;
    for (const auto& [id, seen] : seen_) {
        extra_ids.push_back(id);
    }
    const auto add = [&](const std::wstring& id) {
        if (!id.empty() && id != kSystemSource &&
            std::find(extra_ids.begin(), extra_ids.end(), id) == extra_ids.end()) {
            extra_ids.push_back(id);
        }
    };
    for (const core::RecentApp& app : settings_.recent) {
        add(Lower(app.executable));
    }
    add(source_id_);
    for (const std::wstring& id : extra_ids) {
        if (std::any_of(apps.begin(), apps.end(), [&](const SourceEntry& e) { return e.id == id; })) {
            continue;
        }
        const auto seen = seen_.find(id);
        SourceEntry entry;
        entry.id = id;
        const auto recent = std::find_if(settings_.recent.begin(), settings_.recent.end(),
                                         [&](const core::RecentApp& a) { return Lower(a.executable) == id; });
        const bool known = recent != settings_.recent.end();
        if (seen != seen_.end()) {
            entry.executable = seen->second.executable;
        } else if (known) {
            entry.executable = recent->executable;
        } else {
            entry.executable = settings_.source_executable.empty() ? id : settings_.source_executable;
        }
        entry.root_pid = core::FindAppRootByExecutable(processes, entry.executable);
        entry.running = entry.root_pid != 0;
        if (!entry.running && id != source_id_ && !known) {
            continue;  // closed, and never chosen: drop from the list
        }
        if (entry.running) {
            entry.image_path = core::ProcessImagePath(entry.root_pid);
        }
        if (entry.image_path.empty() && seen != seen_.end()) {
            entry.image_path = seen->second.image_path;
        }
        if (entry.image_path.empty() && known) {
            entry.image_path = recent->image_path;
        }
        // A closed app may have moved with an update: its last name still holds.
        entry.name = !entry.running && known && !recent->name.empty()
                         ? recent->name
                         : CachedFriendlyName(entry.image_path, entry.executable);
        entry.voice_chat = core::IsVoiceChatApp(entry.executable);
        apps.push_back(std::move(entry));
    }

    // Names and places of remembered apps change with their updates.
    for (core::RecentApp& app : settings_.recent) {
        const auto entry = std::find_if(apps.begin(), apps.end(), [&](const SourceEntry& e) {
            return e.running && !e.image_path.empty() && e.id == Lower(app.executable);
        });
        if (entry != apps.end() && (app.name != entry->name || app.image_path != entry->image_path)) {
            app.name = entry->name;
            app.image_path = entry->image_path;
            MarkDirty();
        }
    }

    for (const SourceEntry& entry : apps) {
        if (!entry.image_path.empty()) {
            seen_[entry.id] = {entry.executable, entry.image_path};
        }
    }
    std::stable_sort(apps.begin(), apps.end(), [](const SourceEntry& a, const SourceEntry& b) {
        if (a.active != b.active) {
            return a.active;
        }
        if (a.running != b.running) {
            return a.running;
        }
        return ::CompareStringOrdinal(a.name.c_str(), -1, b.name.c_str(), -1, TRUE) == CSTR_LESS_THAN;
    });

    SourceEntry system;
    system.id = kSystemSource;
    system.name = L"All system audio";
    system.running = true;
    system.active = true;
    system.system = true;
    system.voice_chat = std::any_of(apps.begin(), apps.end(),
                                    [](const SourceEntry& e) { return e.voice_chat && e.running; });
    apps.push_back(std::move(system));
    sources_ = std::move(apps);
}

void AppController::RefreshMicrophones() {
    microphones_ = core::EnumerateCaptureEndpoints();
    installed_mics_.clear();
    for (const core::AudioEndpoint& mic : microphones_) {
        const auto id = installer::ParseEndpointId(mic.id);
        if (id && installer::QueryInstallState(installer::ReadFxSnapshot(*id)) !=
                      installer::InstallState::NotInstalled) {
            installed_mics_.insert(mic.id);
        }
    }
    const auto has = [&](const std::wstring& id) {
        return !id.empty() && std::any_of(microphones_.begin(), microphones_.end(),
                                          [&](const core::AudioEndpoint& m) { return m.id == id; });
    };
    if (has(settings_.microphone_id)) {
        mic_id_ = settings_.microphone_id;
        return;
    }
    if (has(mic_id_)) {
        return;
    }
    // Default capture device, else the first one.
    const auto by_default = std::find_if(microphones_.begin(), microphones_.end(),
                                         [](const core::AudioEndpoint& m) { return m.is_default; });
    mic_id_ = by_default != microphones_.end() ? by_default->id
              : microphones_.empty()           ? std::wstring{}
                                               : microphones_.front().id;
}

void AppController::RefreshInjector() {
    if (mic_id_.empty()) {
        injector_ = {};
        mic_mute_ = {};
        return;
    }
    injector_ = core::QueryInjectorStatus(mic_id_, router_.ConsumerStatus());
    // While Windows Audio restarts there is no answer: the last one stays.
    mic_mute_ = core::QueryCaptureMute(mic_id_).value_or(mic_mute_);
    // Windows loads the effect only after Windows Audio restarted once.
    const bool silent = mic_ready() && !injector_.apo_alive && core::IsMicrophoneInUse(mic_id_);
    unanswered_ = silent ? std::min(unanswered_ + 1, kUnansweredLimit) : 0;
}

// ---------------------------------------------------------------------------
// routing state machine
// ---------------------------------------------------------------------------
void AppController::StopRoute() {
    if (active_target_ || router_.routing()) {
        router_.Stop();
    }
    active_target_.reset();
}

void AppController::UpdateRoute(std::uint64_t now_ms) {
    if (!live_requested_) {
        StopRoute();
        phase_ = LivePhase::Off;
        live_message_.clear();
        return;
    }
    const SourceEntry* source = SelectedSource();
    if (source == nullptr || (!source->system && (!source->running || source->root_pid == 0))) {
        StopRoute();
        phase_ = LivePhase::Waiting;  // attaches as soon as the app runs
        live_message_.clear();
        return;
    }

    const Target desired = source->system ? Target{0, true} : Target{source->root_pid, false};
    const core::RouterStatus status = router_.status();
    if (active_target_ && *active_target_ == desired && status.state == core::RouterState::Routing) {
        phase_ = LivePhase::Live;
        live_message_.clear();
        return;
    }
    if (active_target_ && status.state == core::RouterState::Failed) {
        // The capture stream died (device change, audio service restart).
        log::Warn(L"Capture of {} stopped ({}); reconnecting", source->name,
                  win32::FormatHResult(status.error));
        active_target_.reset();
        next_retry_ms_ = now_ms + 1000;
        phase_ = LivePhase::Error;
        live_message_ = L"Audio changed, reconnecting";
    }
    if (now_ms < next_retry_ms_) {
        return;
    }

    core::RouteConfig config;
    config.target = desired.system ? core::CaptureTarget::EverythingExcept(::GetCurrentProcessId())
                                   : core::CaptureTarget::Application(desired.pid);
    config.inject_gain = settings_.inject_gain;
    config.mute_microphone = settings_.mute_microphone;
    const HRESULT hr = router_.Start(config);
    if (SUCCEEDED(hr)) {
        active_target_ = desired;
        route_failures_ = 0;
        phase_ = LivePhase::Live;
        live_message_.clear();
        log::Info(L"Live: {} (PID {})", source->name, desired.pid);
    } else {
        active_target_.reset();
        phase_ = LivePhase::Error;
        live_message_ = DescribeRouteError(hr, source->name);
        next_retry_ms_ =
            now_ms + kRetryDelayMs[std::min<std::size_t>(route_failures_++, std::size(kRetryDelayMs) - 1)];
    }
}

// ---------------------------------------------------------------------------
// user actions
// ---------------------------------------------------------------------------
void AppController::SelectSource(const std::wstring& id) {
    const std::wstring normalized = Lower(id);
    if (normalized.empty()) {
        return;
    }
    const auto entry = std::find_if(sources_.begin(), sources_.end(),
                                    [&](const SourceEntry& e) { return e.id == normalized; });
    source_id_ = normalized;
    if (normalized == kSystemSource) {
        settings_.source_executable = core::kSystemAudio;
    } else if (entry != sources_.end()) {
        settings_.source_executable = entry->executable;
        core::RememberApp(settings_.recent, {entry->executable, entry->name, entry->image_path});
    } else {
        settings_.source_executable = normalized;
        core::RememberApp(settings_.recent, {normalized, core::StripExeExtension(normalized), {}});
    }
    MarkDirty();
    if (entry == sources_.end()) {
        RefreshSources();  // e.g. --source for an app that is not running yet
    }
    next_retry_ms_ = 0;
    UpdateRoute(::GetTickCount64());
}

void AppController::ForgetSource(const std::wstring& id) {
    const std::wstring normalized = Lower(id);
    const auto entry = std::find_if(sources_.begin(), sources_.end(),
                                    [&](const SourceEntry& e) { return e.id == normalized; });
    if (entry == sources_.end() || entry->running) {
        return;  // a running app would come straight back
    }
    core::ForgetApp(settings_.recent, entry->executable);
    seen_.erase(normalized);
    if (source_id_ == normalized) {
        source_id_.clear();
        settings_.source_executable.clear();
        SetLive(false);
    }
    MarkDirty();
    RefreshSources();
}

void AppController::SetLive(bool on) {
    live_requested_ = on;
    next_retry_ms_ = 0;
    level_ = 0.0f;
    UpdateRoute(::GetTickCount64());
}

void AppController::SetInjectGain(float gain) {
    settings_.inject_gain = std::clamp(gain, 0.0f, kMaxInjectGain);
    router_.SetGains(settings_.inject_gain, settings_.mute_microphone);
    MarkDirty();
}

void AppController::SetMuteMicrophone(bool mute) {
    settings_.mute_microphone = mute;
    router_.SetGains(settings_.inject_gain, settings_.mute_microphone);
    MarkDirty();
}

void AppController::SetVoiceParams(const dsp::VoiceParams& params) {
    settings_.voice = dsp::SanitizeVoiceParams(params);
    voice_.Apply(settings_.voice);
    MarkDirty();
}

void AppController::SelectMicrophone(const std::wstring& id) {
    if (std::none_of(microphones_.begin(), microphones_.end(),
                     [&](const core::AudioEndpoint& m) { return m.id == id; })) {
        return;
    }
    mic_id_ = id;
    settings_.microphone_id = id;
    MarkDirty();
    RefreshInjector();
}

void AppController::MarkDirty() {
    settings_dirty_ = true;
    next_save_ms_ = ::GetTickCount64() + kSaveDelayMs;
}

std::string AppController::SetLiveHotkey(const core::Hotkey& hotkey) {
    if (!hotkey.empty() && !core::IsAllowedHotkey(hotkey.vk, hotkey.mods)) {
        return kHotkeyRule;
    }
    if (const std::string owner = soundboard_.HotkeyOwner(hotkey); !owner.empty()) {
        return owner + " already uses " + hotkey.label + ".";
    }
    settings_.live_hotkey = hotkey;
    soundboard_.SetReservedHotkey(hotkey);
    MarkDirty();
    return {};
}

SetupPreflight AppController::CheckSetup() const {
    SetupPreflight result;
    // One line per app, however many processes it has.
    const auto names = [&](const std::vector<core::AudioSource>& sessions) {
        std::vector<std::string> apps;
        for (const core::AudioSource& session : sessions) {
            if (!session.active) {
                continue;
            }
            std::string name = U8(core::FriendlyAppName(session.image_path, session.executable));
            if (std::find(apps.begin(), apps.end(), name) == apps.end()) {
                apps.push_back(std::move(name));
            }
        }
        return apps;
    };
    const std::vector<core::ProcessEntry> processes = core::SnapshotProcesses();
    result.using_mic = names(ByApp(core::EnumerateMicrophoneUsers(), processes));
    result.playing = names(ByApp(core::EnumerateAudioSources(), processes));
    if (const auto id = installer::ParseEndpointId(mic_id_)) {
        const installer::FxSnapshot snapshot = installer::ReadFxSnapshot(*id);
        result.effect_pack = U8(installer::EffectPackName(snapshot));
        result.enhancements_off = snapshot.EffectsDisabled();
        result.driver_effect = installer::PlanInstall(snapshot, installer::Strategy::Auto).status ==
                               installer::PlanStatus::Refused;
    }
    return result;
}

void AppController::SetSetupProgress(bool busy, std::wstring message, bool error) {
    setup_busy_ = busy;
    setup_message_ = std::move(message);
    setup_error_ = error;
}

// ---------------------------------------------------------------------------
// queries
// ---------------------------------------------------------------------------
const SourceEntry* AppController::SelectedSource() const {
    const auto it = std::find_if(sources_.begin(), sources_.end(),
                                 [&](const SourceEntry& e) { return e.id == source_id_; });
    return it == sources_.end() ? nullptr : &*it;
}

std::wstring AppController::MicrophoneName(const std::wstring& id) const {
    const auto it = std::find_if(microphones_.begin(), microphones_.end(),
                                 [&](const core::AudioEndpoint& m) { return m.id == id; });
    return it == microphones_.end() ? std::wstring{} : it->name;
}

std::wstring AppController::CachedFriendlyName(const std::wstring& image_path,
                                               const std::wstring& executable) {
    if (image_path.empty()) {
        return core::StripExeExtension(executable);
    }
    const auto it = names_.find(image_path);
    if (it != names_.end()) {
        return it->second;
    }
    std::wstring name = core::FriendlyAppName(image_path, executable);
    names_.emplace(image_path, name);
    return name;
}

bool AppController::mic_ready() const noexcept {
    return injector_.endpoint_valid && injector_.install_state != installer::InstallState::NotInstalled &&
           injector_.ring_available;
}

UiState AppController::BuildUiState() const {
    UiState s;
    const bool installed = injector_.endpoint_valid &&
                           injector_.install_state != installer::InstallState::NotInstalled;
    s.installed = installed && injector_.ring_available;
    // Installed by another Windows user: this account still has to run setup
    // once to get access to the shared ring.
    s.setup_view = !s.installed || microphones_.empty();
    s.setup_busy = setup_busy_;
    s.setup_message = U8(setup_message_);
    s.setup_error = setup_error_;

    for (const core::AudioEndpoint& mic : microphones_) {
        s.mics.push_back({U8(mic.id), U8(mic.name), mic.is_default, installed_mics_.contains(mic.id)});
    }
    s.mic_id = U8(mic_id_);
    s.mic_muted_in_windows = mic_mute_.muted;
    s.mic_mute_in_device = mic_mute_.in_device;
    s.enhancements_off = installed && injector_.effects_disabled;
    s.needs_update = installed && (outdated_ || installer::NeedsUpgrade(injector_.install_state));
    s.not_running = installed && unanswered_ >= kUnansweredLimit;
    s.mic_in_use = injector_.apo_alive;
    s.effect_pack = U8(injector_.effect_pack);

    for (const SourceEntry& e : sources_) {
        s.sources.push_back({U8(e.id), U8(e.name), e.image_path.empty() ? std::string{} : U8(e.id),
                             e.running, e.active, e.system, e.voice_chat});
    }
    s.source_id = U8(source_id_);

    s.live_on = live_requested_;
    s.live_phase = live_requested_ ? phase_ : LivePhase::Off;
    s.live_message = U8(live_message_);
    s.gain = settings_.inject_gain;
    s.mute_mic = settings_.mute_microphone;
    return s;
}

float AppController::ReadLevel() {
    const float peak = phase_ == LivePhase::Live ? router_.TakePeak() * settings_.inject_gain : 0.0f;
    level_ = phase_ == LivePhase::Live ? std::max(std::min(peak, 1.0f), level_ * 0.86f) : 0.0f;
    return level_ < 0.005f ? 0.0f : level_;
}

void AppController::SaveSettings() {
    settings_dirty_ = false;
    if (FAILED(core::SaveSettings(settings_path_, settings_))) {
        log::Warn(L"Could not save settings to {}", settings_path_);
    }
}

}  // namespace somike::app
