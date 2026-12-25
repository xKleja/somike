// A folder for one test, deleted afterwards. While it exists %ProgramData%
// points into it, so nothing under test can reach the shared ring of a real
// Somike installation on this PC.
#pragma once

#include <windows.h>

#include <atomic>
#include <filesystem>
#include <string>

namespace somike::test {

class TempFolder {
public:
    TempFolder() {
        static std::atomic<int> counter{0};
        path_ = std::filesystem::temp_directory_path() /
                (L"somike-test-" + std::to_wstring(::GetCurrentProcessId()) + L"-" + std::to_wstring(counter++));
        std::filesystem::create_directories(path_ / L"ProgramData" / L"Somike");
        wchar_t previous[MAX_PATH];
        previous_.assign(previous, ::GetEnvironmentVariableW(L"ProgramData", previous, MAX_PATH));
        ::SetEnvironmentVariableW(L"ProgramData", (path_ / L"ProgramData").c_str());
    }
    ~TempFolder() {
        ::SetEnvironmentVariableW(L"ProgramData", previous_.c_str());
        std::error_code ignored;
        std::filesystem::remove_all(path_, ignored);
    }
    TempFolder(const TempFolder&) = delete;
    TempFolder& operator=(const TempFolder&) = delete;

    [[nodiscard]] const std::filesystem::path& path() const noexcept { return path_; }

private:
    std::filesystem::path path_;
    std::wstring previous_;
};

}  // namespace somike::test
