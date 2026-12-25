#pragma once

#include <optional>
#include <string>
#include <vector>

namespace somike::core {

struct AudioEndpoint {
    std::wstring id;    // IMMDevice::GetId(), e.g. "{0.0.1.00000000}.{guid}"
    std::wstring name;  // friendly name, e.g. "Microphone (USB Audio Device)"
    bool is_default = false;                 // default capture device (console role)
    bool is_default_communications = false;  // default communications capture device
};

// Active capture endpoints (microphones). The calling thread must have COM
// initialised. Returns an empty list on failure.
[[nodiscard]] std::vector<AudioEndpoint> EnumerateCaptureEndpoints();

// The mute of the endpoint in Windows (sound settings, or a headset button that
// Windows handles).
struct EndpointMute {
    bool muted = false;
    // The device mutes itself, before its sound reaches Windows and Somike's
    // effect. Otherwise Windows does it in software, and it is not documented
    // whether that happens before or after the effect.
    bool in_device = false;
};
// nullopt if it cannot be queried.
[[nodiscard]] std::optional<EndpointMute> QueryCaptureMute(const std::wstring& endpoint_id);

// Id of the default capture endpoint for the console role.
[[nodiscard]] std::optional<std::wstring> DefaultCaptureEndpointId();

}  // namespace somike::core
