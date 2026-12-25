#include <windows.h>

#include <string>
#include <vector>

#include "somike/common/hresult.h"
#include "somike/installer/system_install.h"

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

HRESULT WaitForState(SC_HANDLE service, DWORD wanted, DWORD timeout_ms) {
    const ULONGLONG deadline = ::GetTickCount64() + timeout_ms;
    for (;;) {
        SERVICE_STATUS status{};
        if (!::QueryServiceStatus(service, &status)) {
            return win32::LastErrorAsHResult();
        }
        if (status.dwCurrentState == wanted) {
            return S_OK;
        }
        if (::GetTickCount64() > deadline) {
            return HRESULT_FROM_WIN32(ERROR_SERVICE_REQUEST_TIMEOUT);
        }
        ::Sleep(200);
    }
}

// Running services that need `service`, in the order Windows wants them stopped.
std::vector<std::wstring> RunningDependents(SC_HANDLE service) {
    DWORD bytes = 0;
    DWORD count = 0;
    if (::EnumDependentServicesW(service, SERVICE_ACTIVE, nullptr, 0, &bytes, &count) ||
        ::GetLastError() != ERROR_MORE_DATA) {
        return {};
    }
    std::vector<BYTE> buffer(bytes);
    auto* services = reinterpret_cast<ENUM_SERVICE_STATUSW*>(buffer.data());
    if (!::EnumDependentServicesW(service, SERVICE_ACTIVE, services, bytes, &bytes, &count)) {
        return {};
    }
    std::vector<std::wstring> names;
    for (DWORD i = 0; i < count; ++i) {
        names.emplace_back(services[i].lpServiceName);
    }
    return names;
}

// Stops the services that need Windows Audio (Realtek's, for example: Windows
// refuses to stop it while they run) and starts them again when it goes out of
// scope, whatever happened in between.
class PausedDependents {
public:
    PausedDependents(SC_HANDLE manager, SC_HANDLE audio, Report& report) : manager_(manager), report_(report) {
        for (const std::wstring& name : RunningDependents(audio)) {
            ServiceHandle service(::OpenServiceW(manager_, name.c_str(), SERVICE_STOP | SERVICE_QUERY_STATUS));
            SERVICE_STATUS status{};
            if (service && ::ControlService(service.get(), SERVICE_CONTROL_STOP, &status)) {
                stopped_.push_back(name);  // also if it takes too long: it has to run again
                if (SUCCEEDED(WaitForState(service.get(), SERVICE_STOPPED, 10000))) {
                    continue;
                }
            } else if (::GetLastError() == ERROR_SERVICE_NOT_ACTIVE) {
                continue;
            }
            report_.push_back(L"The service " + name + L" did not stop.");
        }
    }
    ~PausedDependents() {
        for (auto name = stopped_.rbegin(); name != stopped_.rend(); ++name) {
            ServiceHandle service(::OpenServiceW(manager_, name->c_str(), SERVICE_START | SERVICE_QUERY_STATUS));
            bool running = false;
            for (int attempt = 0; service && !running && attempt < 5; ++attempt) {
                running = ::StartServiceW(service.get(), 0, nullptr) ||
                          ::GetLastError() == ERROR_SERVICE_ALREADY_RUNNING;
                if (!running) {
                    ::Sleep(1000);
                }
            }
            report_.push_back(L"The service " + *name + (running ? L" runs again." : L" could not be started again."));
        }
    }
    PausedDependents(const PausedDependents&) = delete;
    PausedDependents& operator=(const PausedDependents&) = delete;

private:
    SC_HANDLE manager_;
    Report& report_;
    std::vector<std::wstring> stopped_;
};

}  // namespace

HRESULT RestartAudioService(Report& report) {
    ServiceHandle manager(::OpenSCManagerW(nullptr, nullptr, SC_MANAGER_CONNECT));
    if (!manager) {
        return win32::LastErrorAsHResult();
    }
    ServiceHandle service(::OpenServiceW(manager.get(), L"Audiosrv",
                                         SERVICE_STOP | SERVICE_START | SERVICE_QUERY_STATUS |
                                             SERVICE_ENUMERATE_DEPENDENTS));
    if (!service) {
        return win32::LastErrorAsHResult();
    }

    const PausedDependents dependents(manager.get(), service.get(), report);
    SERVICE_STATUS status{};
    if (!::ControlService(service.get(), SERVICE_CONTROL_STOP, &status)) {
        const DWORD error = ::GetLastError();
        if (error != ERROR_SERVICE_NOT_ACTIVE) {
            if (error == ERROR_DEPENDENT_SERVICES_RUNNING) {
                report.emplace_back(
                    L"Another service keeps Windows Audio running; please reboot instead.");
            }
            return HRESULT_FROM_WIN32(error);
        }
    }
    // From here on the PC has no sound until the service runs again, so keep
    // trying to start it, also if stopping took too long.
    HRESULT hr = WaitForState(service.get(), SERVICE_STOPPED, 20000);
    for (int attempt = 0; attempt < 10; ++attempt) {
        if (::StartServiceW(service.get(), 0, nullptr) ||
            ::GetLastError() == ERROR_SERVICE_ALREADY_RUNNING) {
            hr = WaitForState(service.get(), SERVICE_RUNNING, 5000);
            if (SUCCEEDED(hr)) {
                break;
            }
        } else {
            hr = win32::LastErrorAsHResult();
            ::Sleep(1000);
        }
    }
    if (FAILED(hr)) {
        return hr;
    }
    report.emplace_back(L"Windows Audio service restarted.");
    return S_OK;
}

}  // namespace somike::installer
