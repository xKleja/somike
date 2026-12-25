// The parts of the Windows service manager that AudioPause needs, as an
// interface: the decisions are tested without touching a real service.
#pragma once

#include <windows.h>

#include <cstdint>
#include <memory>
#include <string>
#include <vector>

namespace somike::installer {

enum class ServiceState { Stopped, Starting, Running, Stopping };

struct ServiceInfo {
    ServiceState state = ServiceState::Stopped;
    bool accepts_stop = false;
    bool disabled = false;  // running, but it could not be started again
};

class IServiceControl {
public:
    virtual ~IServiceControl() = default;

    // Fails when this process may not query, stop and start the service.
    [[nodiscard]] virtual HRESULT Query(const std::wstring& name, ServiceInfo& info) = 0;
    // Services that need `name` and are not stopped. May leave out indirect ones.
    [[nodiscard]] virtual HRESULT Dependents(const std::wstring& name, std::vector<std::wstring>& names) = 0;
    // Both only ask; the state changes later.
    [[nodiscard]] virtual HRESULT RequestStop(const std::wstring& name) = 0;
    [[nodiscard]] virtual HRESULT RequestStart(const std::wstring& name) = 0;

    [[nodiscard]] virtual std::uint64_t NowMs() = 0;
    virtual void Sleep(std::uint32_t ms) = 0;
};

[[nodiscard]] std::unique_ptr<IServiceControl> WindowsServiceControl();

}  // namespace somike::installer
