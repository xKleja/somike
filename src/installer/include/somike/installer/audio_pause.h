// Stops Windows Audio and everything that depends on it, and starts it again.
#pragma once

#include <windows.h>

#include <cstdint>
#include <string>
#include <vector>

#include "somike/installer/service_control.h"
#include "somike/installer/system_install.h"

namespace somike::installer {

inline constexpr wchar_t kAudioService[] = L"Audiosrv";

// While Windows Audio is stopped the PC is silent, so:
//   * nothing is stopped until every service involved is known to be
//     stoppable and startable again;
//   * a Stop() that fails starts again whatever it had stopped;
//   * the destructor starts what is still stopped.
class AudioPause {
public:
    // Per service. Together they bound how long the PC can be without sound.
    static constexpr std::uint32_t kStopTimeoutMs = 5000;
    static constexpr std::uint32_t kAudioStopTimeoutMs = 10000;
    static constexpr std::uint32_t kStartTimeoutMs = 10000;
    static constexpr std::uint32_t kAudioStartTimeoutMs = 30000;

    AudioPause(IServiceControl& services, Report& report) : services_(services), report_(report) {}
    ~AudioPause();
    AudioPause(const AudioPause&) = delete;
    AudioPause& operator=(const AudioPause&) = delete;

    // On failure sound works as before and reason() says why.
    [[nodiscard]] HRESULT Stop();
    // Success means that Windows Audio runs. Dependent services that did not
    // come back are in lost().
    [[nodiscard]] HRESULT Start();

    [[nodiscard]] const std::wstring& reason() const noexcept { return reason_; }
    [[nodiscard]] const std::vector<std::wstring>& lost() const noexcept { return lost_; }

private:
    // The services that need Windows Audio, each after those that need it.
    [[nodiscard]] HRESULT Collect(const std::wstring& name, std::vector<std::wstring>& order);
    [[nodiscard]] HRESULT Check(const std::wstring& name);
    [[nodiscard]] HRESULT StopAll();
    [[nodiscard]] HRESULT StopOne(const std::wstring& name, std::uint32_t timeout_ms);
    [[nodiscard]] HRESULT StartOne(const std::wstring& name, std::uint32_t timeout_ms);
    HRESULT Refuse(const std::wstring& name, HRESULT hr);

    IServiceControl& services_;
    Report& report_;
    std::wstring reason_;
    std::vector<std::wstring> stopped_;  // in the order they were stopped; Windows Audio last
    std::vector<std::wstring> lost_;
};

}  // namespace somike::installer
