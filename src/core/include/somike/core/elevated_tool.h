#pragma once

#include <windows.h>

#include <string>
#include <vector>

namespace somike::core {

inline constexpr wchar_t kApoCtlExecutable[] = L"somike-apoctl.exe";

struct ElevatedToolResult {
    HRESULT hr = E_FAIL;     // launch result; HRESULT_FROM_WIN32(ERROR_CANCELLED) if UAC was declined
    DWORD exit_code = 1;     // somike-apoctl exit code (valid when hr succeeded)
    std::string report;      // everything the tool printed (UTF-8)
};

// Directory of the DLL or executable this code is linked into. The helper and
// the APO are only ever taken from there.
[[nodiscard]] std::wstring ModuleDirectory();

// Pure. Quotes the arguments so that CommandLineToArgvW and the C runtime
// split the line into exactly the same arguments again.
[[nodiscard]] std::wstring BuildCommandLine(const std::vector<std::wstring>& arguments);

// Runs the somike-apoctl.exe next to this module elevated via UAC, waits for
// it and collects its report. Blocks for as long as the permission prompt is
// open: call from a worker thread.
[[nodiscard]] ElevatedToolResult RunApoCtlElevated(HWND owner, std::vector<std::wstring> arguments);

}  // namespace somike::core
