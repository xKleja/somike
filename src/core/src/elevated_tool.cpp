#include "somike/core/elevated_tool.h"

#include <shellapi.h>

#include "somike/common/hresult.h"
#include "somike/common/log.h"
#include "somike/common/unique_handle.h"
#include "somike/core/report_pipe.h"
#include "somike/core/user_account.h"

namespace somike::core {

std::wstring ModuleDirectory() {
    HMODULE module = nullptr;
    ::GetModuleHandleExW(
        GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCWSTR>(&ModuleDirectory), &module);
    std::wstring path(MAX_PATH, L'\0');
    for (;;) {
        const DWORD length = ::GetModuleFileNameW(module, path.data(), static_cast<DWORD>(path.size()));
        if (length == 0) {
            return {};
        }
        if (length < path.size()) {
            path.resize(length);
            break;
        }
        path.resize(path.size() * 2);
    }
    path.resize(path.find_last_of(L'\\'));
    return path;
}

std::wstring BuildCommandLine(const std::vector<std::wstring>& arguments) {
    std::wstring line;
    for (const std::wstring& argument : arguments) {
        if (!line.empty()) {
            line += L' ';
        }
        line += L'"';
        std::size_t backslashes = 0;
        for (const wchar_t c : argument) {
            if (c == L'\\') {
                ++backslashes;
                continue;
            }
            // Backslashes only count as escapes in front of a quote.
            line.append(c == L'"' ? backslashes * 2 + 1 : backslashes, L'\\');
            backslashes = 0;
            line += c;
        }
        line.append(backslashes * 2, L'\\');
        line += L'"';
    }
    return line;
}

ElevatedToolResult RunApoCtlElevated(HWND owner, std::vector<std::wstring> arguments) {
    ElevatedToolResult result;
    const std::wstring directory = ModuleDirectory();
    if (directory.empty()) {
        result.hr = win32::LastErrorAsHResult();
        return result;
    }
    const std::wstring tool = directory + L"\\" + kApoCtlExecutable;

    // Another person's administrator account may answer the prompt: tell the
    // helper who is going to use Somike.
    arguments.insert(arguments.end(), {L"--user", CurrentUserSid()});
    ReportPipe pipe;
    const HRESULT piped = pipe.Create();
    if (SUCCEEDED(piped)) {
        arguments.insert(arguments.end(), {L"--report-pipe", pipe.name()});
    } else {
        log::Warn(L"No report from the setup helper: {}", win32::FormatHResult(piped));
    }
    const std::wstring parameters = BuildCommandLine(arguments);
    log::Info(L"Running {} {}", tool, parameters);

    SHELLEXECUTEINFOW info{};
    info.cbSize = sizeof(info);
    info.fMask = SEE_MASK_NOCLOSEPROCESS | SEE_MASK_NOASYNC | SEE_MASK_FLAG_NO_UI;
    info.hwnd = owner;
    info.lpVerb = L"runas";
    info.lpFile = tool.c_str();
    info.lpParameters = parameters.c_str();
    info.lpDirectory = directory.c_str();
    info.nShow = SW_HIDE;
    if (!::ShellExecuteExW(&info)) {
        result.hr = win32::LastErrorAsHResult();
        return result;
    }
    const win32::UniqueHandle process(info.hProcess);
    if (!process) {
        result.hr = E_UNEXPECTED;
        return result;
    }
    if (SUCCEEDED(piped)) {
        result.report = pipe.Collect(process.get());
    }
    ::WaitForSingleObject(process.get(), INFINITE);
    ::GetExitCodeProcess(process.get(), &result.exit_code);
    result.hr = S_OK;
    return result;
}

}  // namespace somike::core
