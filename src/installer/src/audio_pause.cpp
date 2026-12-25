#include "somike/installer/audio_pause.h"

#include <algorithm>

#include "somike/common/hresult.h"

namespace somike::installer {

namespace {

constexpr std::uint32_t kPollMs = 50;
constexpr std::uint32_t kRetryStartMs = 500;
constexpr HRESULT kNotActive = __HRESULT_FROM_WIN32(ERROR_SERVICE_NOT_ACTIVE);
constexpr HRESULT kTimeout = __HRESULT_FROM_WIN32(ERROR_SERVICE_REQUEST_TIMEOUT);

}  // namespace

AudioPause::~AudioPause() {
    if (!stopped_.empty()) {
        (void)Start();
    }
}

HRESULT AudioPause::Refuse(const std::wstring& name, HRESULT hr) {
    reason_ = name == kAudioService ? std::wstring(L"Windows Audio cannot be restarted")
                                    : L"the service " + name + L" keeps Windows Audio running";
    report_.push_back(L"Cannot stop the service " + name + L": " + win32::FormatHResult(hr));
    return hr;
}

HRESULT AudioPause::Collect(const std::wstring& name, std::vector<std::wstring>& order) {
    std::vector<std::wstring> dependents;
    if (const HRESULT hr = services_.Dependents(name, dependents); FAILED(hr)) {
        return Refuse(name, hr);
    }
    for (const std::wstring& dependent : dependents) {
        if (std::find(order.begin(), order.end(), dependent) != order.end()) {
            continue;
        }
        if (const HRESULT hr = Collect(dependent, order); FAILED(hr)) {
            return hr;
        }
        if (std::find(order.begin(), order.end(), dependent) == order.end()) {
            order.push_back(dependent);
        }
    }
    return S_OK;
}

HRESULT AudioPause::Check(const std::wstring& name) {
    ServiceInfo info;
    const std::uint64_t deadline = services_.NowMs() + kStopTimeoutMs;
    for (;;) {
        if (const HRESULT hr = services_.Query(name, info); FAILED(hr)) {
            return Refuse(name, hr);  // e.g. protected: administrators may not stop it
        }
        if (info.state != ServiceState::Starting) {
            break;
        }
        if (services_.NowMs() > deadline) {
            return Refuse(name, kTimeout);
        }
        services_.Sleep(kPollMs);
    }
    if (info.disabled) {
        return Refuse(name, HRESULT_FROM_WIN32(ERROR_SERVICE_DISABLED));
    }
    if (info.state == ServiceState::Running && !info.accepts_stop) {
        return Refuse(name, HRESULT_FROM_WIN32(ERROR_INVALID_SERVICE_CONTROL));
    }
    return S_OK;
}

HRESULT AudioPause::StopOne(const std::wstring& name, std::uint32_t timeout_ms) {
    ServiceInfo info;
    HRESULT hr = services_.Query(name, info);
    if (FAILED(hr) || info.state == ServiceState::Stopped) {
        return hr;
    }
    if (info.state != ServiceState::Stopping) {
        hr = services_.RequestStop(name);
        if (FAILED(hr) && hr != kNotActive) {
            return hr;
        }
    }
    stopped_.push_back(name);  // also if it takes too long: it has to run again
    const std::uint64_t deadline = services_.NowMs() + timeout_ms;
    for (;;) {
        hr = services_.Query(name, info);
        if (FAILED(hr) || info.state == ServiceState::Stopped) {
            return hr;
        }
        if (services_.NowMs() > deadline) {
            return kTimeout;
        }
        services_.Sleep(kPollMs);
    }
}

HRESULT AudioPause::StopAll() {
    constexpr HRESULT kDependentsRunning = __HRESULT_FROM_WIN32(ERROR_DEPENDENT_SERVICES_RUNNING);
    HRESULT hr = S_OK;
    // Twice: a dependent service may start while we are at it.
    for (int pass = 0; pass < 2; ++pass) {
        std::vector<std::wstring> order;
        hr = Collect(kAudioService, order);
        for (std::size_t i = 0; SUCCEEDED(hr) && i < order.size(); ++i) {
            hr = Check(order[i]);
        }
        if (SUCCEEDED(hr)) hr = Check(kAudioService);
        if (FAILED(hr)) {
            return hr;
        }
        for (const std::wstring& name : order) {
            hr = StopOne(name, kStopTimeoutMs);
            if (FAILED(hr)) {
                return Refuse(name, hr);
            }
        }
        hr = StopOne(kAudioService, kAudioStopTimeoutMs);
        if (hr != kDependentsRunning) {
            break;
        }
    }
    return SUCCEEDED(hr) ? S_OK : Refuse(kAudioService, hr);
}

HRESULT AudioPause::Stop() {
    const HRESULT hr = StopAll();
    if (FAILED(hr) && !stopped_.empty()) {
        (void)Start();
    }
    return hr;
}

HRESULT AudioPause::StartOne(const std::wstring& name, std::uint32_t timeout_ms) {
    const std::uint64_t deadline = services_.NowMs() + timeout_ms;
    HRESULT last = kTimeout;
    for (;;) {
        ServiceInfo info;
        const HRESULT hr = services_.Query(name, info);
        if (SUCCEEDED(hr) && info.state == ServiceState::Running) {
            return S_OK;
        }
        if (services_.NowMs() > deadline) {
            return last;
        }
        if (SUCCEEDED(hr) && info.state == ServiceState::Stopped) {
            if (const HRESULT start = services_.RequestStart(name); FAILED(start)) {
                last = start;
                services_.Sleep(kRetryStartMs);
                continue;
            }
        }
        services_.Sleep(kPollMs);
    }
}

HRESULT AudioPause::Start() {
    std::vector<std::wstring> names;
    names.swap(stopped_);
    // Also if it was stopped before we came: nothing works without it.
    const HRESULT audio = StartOne(kAudioService, kAudioStartTimeoutMs);
    if (FAILED(audio)) {
        report_.push_back(L"Windows Audio did not start again: " + win32::FormatHResult(audio));
    }
    for (auto name = names.rbegin(); name != names.rend(); ++name) {
        if (*name == kAudioService) {
            continue;
        }
        const HRESULT hr = SUCCEEDED(audio) ? StartOne(*name, kStartTimeoutMs) : audio;
        if (FAILED(hr)) {
            report_.push_back(L"The service " + *name + L" did not start again: " + win32::FormatHResult(hr));
            if (std::find(lost_.begin(), lost_.end(), *name) == lost_.end()) {
                lost_.push_back(*name);
            }
        } else {
            std::erase(lost_, *name);
        }
    }
    return audio;
}

}  // namespace somike::installer
