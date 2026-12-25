#include "somike/core/injector_status.h"

#include <windows.h>

#include <vector>

#include "somike/common/ring_path.h"
#include "somike/core/elevated_tool.h"
#include "somike/installer/endpoint_id.h"
#include "somike/installer/ring_access.h"
#include "somike/installer/system_install.h"
#include "somike/protocol/apo_identity.h"

namespace somike::core {

namespace {

// 0 if the file is missing or has no version.
std::uint64_t FileVersion(const std::wstring& path) {
    DWORD ignored = 0;
    std::vector<BYTE> data(::GetFileVersionInfoSizeW(path.c_str(), &ignored));
    VS_FIXEDFILEINFO* info = nullptr;
    UINT length = 0;
    if (data.empty() || !::GetFileVersionInfoW(path.c_str(), 0, static_cast<DWORD>(data.size()), data.data()) ||
        !::VerQueryValueW(data.data(), L"\\", reinterpret_cast<void**>(&info), &length) || length < sizeof(*info)) {
        return 0;
    }
    return (std::uint64_t{info->dwFileVersionMS} << 32) | info->dwFileVersionLS;
}

}  // namespace

bool InstallationOutdated() {
    const std::optional<std::wstring> installed = installer::RegisteredApoPath();
    if (!installed) {
        return false;
    }
    const std::wstring bundled = ModuleDirectory() + L"\\" + protocol::kApoDllName;
    return FileVersion(*installed) < FileVersion(bundled) || installer::GrantsInteractiveUsers(paths::RingFile());
}

InjectorStatus QueryInjectorStatus(const std::wstring& endpoint_id,
                                   const std::optional<dsp::ConsumerSnapshot>& consumer) {
    InjectorStatus status;

    if (const auto id = installer::ParseEndpointId(endpoint_id)) {
        status.endpoint_valid = true;
        const installer::FxSnapshot snapshot = installer::ReadFxSnapshot(*id);
        status.install_state = installer::QueryInstallState(snapshot);
        status.effects_disabled = snapshot.EffectsDisabled();
        status.effect_pack = installer::EffectPackName(snapshot);
    }

    if (consumer) {
        status.ring_available = true;
        if (consumer->heartbeat_ms != 0) {
            const std::uint64_t now = ::GetTickCount64();
            const std::uint64_t then = consumer->heartbeat_ms;
            // Far in the future: left behind before a reboot.
            status.apo_alive = (now > then ? now - then : then - now) < kApoAliveThresholdMs;
        }
    }
    return status;
}

}  // namespace somike::core
