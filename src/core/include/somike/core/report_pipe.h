// How the elevated setup helper reports back to the app that started it.
//
// The app creates a named pipe and passes its name; the helper writes its
// output into it. The elevated process never creates a file in a place the
// user can write to, so there is nothing to redirect with links. Both sides
// distrust each other: the app only accepts the process it started, and the
// helper only opens names of this exact form and does not let the other end
// act in its name.
#pragma once

#include <windows.h>

#include <cstddef>
#include <string>
#include <string_view>

#include "somike/common/unique_handle.h"

namespace somike::core {

inline constexpr std::size_t kMaxReportBytes = 48 * 1024;

class ReportPipe {
public:
    ReportPipe() = default;
    ~ReportPipe();
    ReportPipe(const ReportPipe&) = delete;
    ReportPipe& operator=(const ReportPipe&) = delete;

    // Creates the pipe with a random name for the current user, SYSTEM and Administrators.
    [[nodiscard]] HRESULT Create();
    [[nodiscard]] const std::wstring& name() const noexcept { return name_; }

    // Blocks until `process` has reported or ended; returns what it sent.
    [[nodiscard]] std::string Collect(HANDLE process);

private:
    // Waits for the pending operation; false when it failed or the process ended without it.
    bool Finish(HANDLE process, DWORD& bytes);
    void Cancel() noexcept;

    std::wstring name_;
    win32::UniqueFileHandle pipe_;
    win32::UniqueHandle event_;
    OVERLAPPED overlapped_{};
    bool pending_ = false;  // the system may still write to overlapped_
};

// Exactly the names Create() makes: never a path.
[[nodiscard]] bool IsReportPipeName(std::wstring_view name) noexcept;
// Helper side. Long reports lose their beginning, not the result at the end.
[[nodiscard]] HRESULT SendReport(std::wstring_view pipe_name, std::string_view report);

}  // namespace somike::core
