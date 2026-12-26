// The C ABI of somike_engine.dll (somike_engine.h). No C++ exception leaves it.
#include <windows.h>
#include <knownfolders.h>
#include <shlobj.h>

#include <memory>
#include <string>

#include "engine_test_hook.h"
#include "engine_thread.h"
#include "somike/common/log.h"
#include "somike/core/settings.h"
#include "somike/version.h"

struct SomikeEngine {
    std::shared_ptr<somike::engine::EngineThread> thread;
};

namespace {

constexpr LONGLONG kMaxLogBytes = 1024 * 1024;

// %LOCALAPPDATA%\Somike
std::wstring LocalDataDirectory() {
    PWSTR folder = nullptr;
    std::wstring result;
    if (SUCCEEDED(::SHGetKnownFolderPath(FOLDERID_LocalAppData, KF_FLAG_CREATE, nullptr, &folder))) {
        result = std::wstring(folder) + L"\\Somike";
        ::CreateDirectoryW(result.c_str(), nullptr);
    }
    ::CoTaskMemFree(folder);
    return result;
}

// Starts over when the log has grown beyond 1 MB.
void OpenLog(const std::wstring& path) {
    WIN32_FILE_ATTRIBUTE_DATA info{};
    if (::GetFileAttributesExW(path.c_str(), GetFileExInfoStandard, &info)) {
        const LONGLONG size = (static_cast<LONGLONG>(info.nFileSizeHigh) << 32) | info.nFileSizeLow;
        if (size > kMaxLogBytes) {
            ::DeleteFileW(path.c_str());
        }
    }
    somike::log::SetFile(path);
    somike::log::Info(L"Somike {} starting", SOMIKE_VERSION_WSTRING);
}

SomikeEngine* Create(SomikeEventFn on_event, void* context, somike::engine::EnginePaths paths) {
    if (on_event == nullptr) {
        return nullptr;
    }
    auto engine = std::make_unique<SomikeEngine>();
    engine->thread = somike::engine::EngineThread::Start(on_event, context, std::move(paths));
    return engine->thread ? engine.release() : nullptr;
}

}  // namespace

extern "C" {

uint32_t __cdecl somike_abi_version(void) { return SOMIKE_ENGINE_ABI; }

SomikeEngine* __cdecl somike_create(SomikeEventFn on_event, void* context) {
    try {
        const std::wstring data = LocalDataDirectory();
        if (data.empty()) {
            return nullptr;
        }
        OpenLog(data + L"\\somike.log");
        return Create(on_event, context,
                      {somike::core::DefaultSettingsPath(), data + L"\\Soundboard", data});
    } catch (...) {
        return nullptr;
    }
}

SomikeEngine* __cdecl somike_create_for_test(SomikeEventFn on_event, void* context,
                                             const wchar_t* data_directory) {
    try {
        const std::wstring data = data_directory;
        return Create(on_event, context, {data + L"\\settings.ini", data + L"\\Soundboard", data});
    } catch (...) {
        return nullptr;
    }
}

int32_t __cdecl somike_post(SomikeEngine* engine, const char* json) {
    try {
        return engine != nullptr && json != nullptr && engine->thread->Post(json) ? 1 : 0;
    } catch (...) {
        return 0;
    }
}

void __cdecl somike_destroy(SomikeEngine* engine) {
    const std::unique_ptr<SomikeEngine> owner(engine);
    if (!owner) {
        return;
    }
    try {
        owner->thread->Shutdown();
    } catch (...) {
        somike::log::Error(L"The engine did not shut down cleanly");
    }
}

}  // extern "C"
