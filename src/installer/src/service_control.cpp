#include "somike/installer/service_control.h"

#include "somike/common/hresult.h"

namespace somike::installer {

namespace {

class ServiceHandle {
public:
    explicit ServiceHandle(SC_HANDLE handle) noexcept : handle_(handle) {}
    ~ServiceHandle() {
        if (handle_ != nullptr) {
            ::CloseServiceHandle(handle_);
        }
    }
    ServiceHandle(const ServiceHandle&) = delete;
    ServiceHandle& operator=(const ServiceHandle&) = delete;

    [[nodiscard]] SC_HANDLE get() const noexcept { return handle_; }
    explicit operator bool() const noexcept { return handle_ != nullptr; }

private:
    SC_HANDLE handle_;
};

ServiceState StateFrom(DWORD state) {
    switch (state) {
        case SERVICE_STOPPED:
            return ServiceState::Stopped;
        case SERVICE_START_PENDING:
            return ServiceState::Starting;
        case SERVICE_STOP_PENDING:
            return ServiceState::Stopping;
        default:
            return ServiceState::Running;  // paused ones hold Windows Audio just the same
    }
}

class WindowsServices final : public IServiceControl {
public:
    HRESULT Query(const std::wstring& name, ServiceInfo& info) override {
        const ServiceHandle service(
            Open(name, SERVICE_QUERY_STATUS | SERVICE_QUERY_CONFIG | SERVICE_START | SERVICE_STOP));
        SERVICE_STATUS status{};
        if (!service || !::QueryServiceStatus(service.get(), &status)) {
            return win32::LastErrorAsHResult();
        }
        info.state = StateFrom(status.dwCurrentState);
        info.accepts_stop = (status.dwControlsAccepted & SERVICE_ACCEPT_STOP) != 0;

        DWORD bytes = 0;
        ::QueryServiceConfigW(service.get(), nullptr, 0, &bytes);
        std::vector<BYTE> buffer(bytes);
        auto* config = reinterpret_cast<QUERY_SERVICE_CONFIGW*>(buffer.data());
        if (buffer.empty() || !::QueryServiceConfigW(service.get(), config, bytes, &bytes)) {
            return win32::LastErrorAsHResult();
        }
        info.disabled = config->dwStartType == SERVICE_DISABLED;
        return S_OK;
    }

    HRESULT Dependents(const std::wstring& name, std::vector<std::wstring>& names) override {
        names.clear();
        const ServiceHandle service(Open(name, SERVICE_ENUMERATE_DEPENDENTS));
        if (!service) {
            return win32::LastErrorAsHResult();
        }
        DWORD bytes = 0;
        DWORD count = 0;
        // The list can grow between the two calls.
        for (int attempt = 0; attempt < 5; ++attempt) {
            std::vector<BYTE> buffer(bytes);
            auto* services = reinterpret_cast<ENUM_SERVICE_STATUSW*>(buffer.data());
            if (::EnumDependentServicesW(service.get(), SERVICE_ACTIVE, buffer.empty() ? nullptr : services, bytes,
                                         &bytes, &count)) {
                for (DWORD i = 0; i < count; ++i) {
                    names.emplace_back(services[i].lpServiceName);
                }
                return S_OK;
            }
            if (::GetLastError() != ERROR_MORE_DATA) {
                break;
            }
        }
        return win32::LastErrorAsHResult();
    }

    HRESULT RequestStop(const std::wstring& name) override {
        const ServiceHandle service(Open(name, SERVICE_STOP));
        SERVICE_STATUS status{};
        return service && ::ControlService(service.get(), SERVICE_CONTROL_STOP, &status)
                   ? S_OK
                   : win32::LastErrorAsHResult();
    }

    HRESULT RequestStart(const std::wstring& name) override {
        const ServiceHandle service(Open(name, SERVICE_START));
        return service && ::StartServiceW(service.get(), 0, nullptr) ? S_OK : win32::LastErrorAsHResult();
    }

    std::uint64_t NowMs() override { return ::GetTickCount64(); }
    void Sleep(std::uint32_t ms) override { ::Sleep(ms); }

private:
    [[nodiscard]] SC_HANDLE Open(const std::wstring& name, DWORD access) const {
        return manager_ ? ::OpenServiceW(manager_.get(), name.c_str(), access) : nullptr;
    }

    const ServiceHandle manager_{::OpenSCManagerW(nullptr, nullptr, SC_MANAGER_CONNECT)};
};

}  // namespace

std::unique_ptr<IServiceControl> WindowsServiceControl() { return std::make_unique<WindowsServices>(); }

}  // namespace somike::installer
