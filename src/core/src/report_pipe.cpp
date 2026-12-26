#include "somike/core/report_pipe.h"

#include <sddl.h>

#include <algorithm>
#include <random>

#include "somike/common/hresult.h"
#include "somike/core/user_account.h"

namespace somike::core {

namespace {

constexpr std::wstring_view kNamePrefix = L"somike-report-";
constexpr std::size_t kNameDigits = 32;
constexpr std::wstring_view kPipeRoot = L"\\\\.\\pipe\\";
constexpr DWORD kPipeBufferBytes = 64 * 1024;  // a whole report: the helper never waits for the app
constexpr DWORD kAfterExitMs = 1000;

std::wstring RandomName() {
    static constexpr wchar_t kHex[] = L"0123456789abcdef";
    std::random_device random;
    std::wstring name(kNamePrefix);
    for (std::size_t i = 0; i < kNameDigits; ++i) {
        name += kHex[random() & 0xF];
    }
    return name;
}

}  // namespace

bool IsReportPipeName(std::wstring_view name) noexcept {
    return name.size() == kNamePrefix.size() + kNameDigits && name.starts_with(kNamePrefix) &&
           std::all_of(name.begin() + kNamePrefix.size(), name.end(),
                       [](wchar_t c) { return (c >= L'0' && c <= L'9') || (c >= L'a' && c <= L'f'); });
}

HRESULT ReportPipe::Create() {
    const std::wstring user = CurrentUserSid();
    if (user.empty()) {
        return win32::LastErrorAsHResult();
    }
    const std::wstring sddl = L"D:P(A;;GA;;;SY)(A;;GRGW;;;BA)(A;;GA;;;" + user + L")";
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    if (!::ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl.c_str(), SDDL_REVISION_1, &descriptor,
                                                                nullptr)) {
        return win32::LastErrorAsHResult();
    }
    SECURITY_ATTRIBUTES security{sizeof(security), descriptor, FALSE};
    name_ = RandomName();
    pipe_.reset(::CreateNamedPipeW((std::wstring(kPipeRoot) + name_).c_str(),
                                   PIPE_ACCESS_INBOUND | FILE_FLAG_OVERLAPPED | FILE_FLAG_FIRST_PIPE_INSTANCE,
                                   PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT | PIPE_REJECT_REMOTE_CLIENTS, 1, 0,
                                   kPipeBufferBytes, 0, &security));
    const HRESULT hr = pipe_ ? S_OK : win32::LastErrorAsHResult();
    ::LocalFree(descriptor);
    if (FAILED(hr)) {
        return hr;
    }
    event_.reset(::CreateEventW(nullptr, TRUE, FALSE, nullptr));
    if (!event_) {
        return win32::LastErrorAsHResult();
    }
    // Listen before the helper starts: it may be done before we get to Collect().
    overlapped_.hEvent = event_.get();
    if (::ConnectNamedPipe(pipe_.get(), &overlapped_) || ::GetLastError() != ERROR_IO_PENDING) {
        return E_UNEXPECTED;  // nobody else knows the name yet
    }
    pending_ = true;
    return S_OK;
}

ReportPipe::~ReportPipe() { Cancel(); }

void ReportPipe::Cancel() noexcept {
    if (pending_) {
        DWORD bytes = 0;
        ::CancelIoEx(pipe_.get(), &overlapped_);
        ::GetOverlappedResult(pipe_.get(), &overlapped_, &bytes, TRUE);
        pending_ = false;
    }
}

bool ReportPipe::Finish(HANDLE process, DWORD& bytes) {
    const HANDLE waits[] = {event_.get(), process};
    if (::WaitForMultipleObjects(2, waits, FALSE, INFINITE) != WAIT_OBJECT_0 &&
        ::WaitForSingleObject(event_.get(), kAfterExitMs) != WAIT_OBJECT_0) {
        Cancel();
        return false;
    }
    pending_ = false;
    return ::GetOverlappedResult(pipe_.get(), &overlapped_, &bytes, TRUE) != FALSE;
}

std::string ReportPipe::Collect(HANDLE process) {
    std::string report;
    DWORD bytes = 0;
    ULONG client = 0;
    if (!Finish(process, bytes) || !::GetNamedPipeClientProcessId(pipe_.get(), &client) ||
        client != ::GetProcessId(process)) {
        pipe_.reset();
        return report;
    }
    char buffer[4096];
    while (report.size() < kMaxReportBytes) {
        ::ResetEvent(event_.get());
        if (!::ReadFile(pipe_.get(), buffer, sizeof(buffer), nullptr, &overlapped_) &&
            ::GetLastError() != ERROR_IO_PENDING) {
            break;  // ERROR_BROKEN_PIPE: the helper is done
        }
        pending_ = true;
        if (!Finish(process, bytes) || bytes == 0) {
            break;
        }
        report.append(buffer, bytes);
    }
    pipe_.reset();
    return report;
}

HRESULT SendReport(std::wstring_view pipe_name, std::string_view report) {
    if (!IsReportPipeName(pipe_name)) {
        return E_INVALIDARG;
    }
    if (report.size() > kMaxReportBytes) {
        report.remove_prefix(report.size() - kMaxReportBytes);
    }
    const win32::UniqueFileHandle pipe(::CreateFileW((std::wstring(kPipeRoot) + std::wstring(pipe_name)).c_str(),
                                                     GENERIC_WRITE, 0, nullptr, OPEN_EXISTING,
                                                     SECURITY_SQOS_PRESENT | SECURITY_ANONYMOUS, nullptr));
    DWORD written = 0;
    if (!pipe || !::WriteFile(pipe.get(), report.data(), static_cast<DWORD>(report.size()), &written, nullptr)) {
        return win32::LastErrorAsHResult();
    }
    return S_OK;
}

}  // namespace somike::core
