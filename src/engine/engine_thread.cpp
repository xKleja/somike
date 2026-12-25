#include "engine_thread.h"

#include <future>
#include <system_error>

#include "engine_session.h"
#include "somike/common/hresult.h"
#include "somike/common/log.h"
#include "somike/common/strings.h"
#include "somike/core/com_init.h"

namespace somike::engine {

namespace {

constexpr wchar_t kWindowClass[] = L"Somike.Engine";
constexpr UINT kWakeMessage = WM_APP + 1;
constexpr UINT kStopMessage = WM_APP + 2;
constexpr DWORD kShutdownTimeoutMs = 8000;

HINSTANCE ThisModule() noexcept {
    HMODULE module = nullptr;
    ::GetModuleHandleExW(
        GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCWSTR>(&ThisModule), &module);
    return module;
}

}  // namespace

void PinModule() noexcept {
    HMODULE module = nullptr;
    ::GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
                         reinterpret_cast<LPCWSTR>(&PinModule), &module);
}

EngineThread::EngineThread(SomikeEventFn on_event, void* context, EnginePaths paths)
    : on_event_(on_event), context_(context), paths_(std::move(paths)) {}

std::shared_ptr<EngineThread> EngineThread::Start(SomikeEventFn on_event, void* context,
                                                  EnginePaths paths) {
    auto engine = std::make_shared<EngineThread>(on_event, context, std::move(paths));
    std::promise<bool> started;
    std::future<bool> result = started.get_future();
    // The thread shares ownership, so the object outlives a thread left behind.
    engine->thread_ = std::thread([engine, promise = std::move(started)]() mutable {
        engine->Main([&](bool ok) { promise.set_value(ok); });
    });
    if (!result.get()) {
        engine->thread_.join();
        return nullptr;
    }
    return engine;
}

bool EngineThread::Post(std::string_view command) {
    if (command.size() > kMaxCommandBytes) {
        return false;
    }
    std::scoped_lock lock(queue_mutex_);
    if (closing_ || hwnd_ == nullptr || commands_.size() >= kMaxQueuedCommands) {
        return false;
    }
    commands_.emplace_back(command);
    Wake();
    return true;
}

void EngineThread::Run(Task task) {
    std::scoped_lock lock(queue_mutex_);
    if (!closing_ && hwnd_ != nullptr) {
        tasks_.push_back(std::move(task));
        Wake();
    }
}

// queue_mutex_ held. A lost wake-up is made good by the next timer tick.
void EngineThread::Wake() const noexcept { ::PostMessageW(hwnd_, kWakeMessage, 0, 0); }

void EngineThread::Emit(const std::string& json) {
    std::scoped_lock lock(callback_mutex_);
    if (!closing_) {
        on_event_(json.c_str(), context_);
    }
}

void EngineThread::Shutdown() {
    closing_ = true;
    {
        std::scoped_lock lock(queue_mutex_);
        if (hwnd_ != nullptr) {
            ::PostMessageW(hwnd_, kStopMessage, 0, 0);
        }
    }
    if (::GetCurrentThreadId() == thread_id_) {
        PinModule();
        thread_.detach();
        return;
    }
    if (::WaitForSingleObject(thread_.native_handle(), kShutdownTimeoutMs) == WAIT_OBJECT_0) {
        thread_.join();
        return;
    }
    log::Error(L"The engine thread does not answer; leaving it behind");
    PinModule();
    thread_.detach();
    // A callback that is running right now still ends before this returns.
    const std::scoped_lock lock(callback_mutex_);
}

// ---------------------------------------------------------------------------
// engine thread
// ---------------------------------------------------------------------------
void EngineThread::Main(const std::function<void(bool)>& started) {
    thread_id_ = ::GetCurrentThreadId();
    ::SetThreadDescription(::GetCurrentThread(), L"Somike engine");
    const core::ComInit com(COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE);

    const HINSTANCE module = ThisModule();
    WNDCLASSEXW window_class{};
    window_class.cbSize = sizeof(window_class);
    window_class.lpfnWndProc = WindowProc;
    window_class.hInstance = module;
    window_class.lpszClassName = kWindowClass;
    ::RegisterClassExW(&window_class);  // fails if another engine registered it: fine
    const HWND hwnd = com.usable() ? ::CreateWindowExW(0, kWindowClass, L"", 0, 0, 0, 0, 0,
                                                       HWND_MESSAGE, nullptr, module, this)
                                   : nullptr;
    if (hwnd == nullptr) {
        log::Error(L"Cannot create the engine window: {}",
                   win32::FormatHResult(win32::LastErrorAsHResult()));
        started(false);
        return;
    }
    {
        std::scoped_lock lock(queue_mutex_);
        hwnd_ = hwnd;
    }
    started(true);

    try {
        EngineSession session(*this, hwnd, paths_);
        session_ = &session;
        ::PostMessageW(hwnd, kWakeMessage, 0, 0);  // commands may have come in meanwhile
        MSG message{};
        while (!closing_ && ::GetMessageW(&message, nullptr, 0, 0) > 0) {
            ::DispatchMessageW(&message);
        }
        session_ = nullptr;
    } catch (const std::exception& e) {
        session_ = nullptr;
        log::Error(L"The engine stopped: {}", text::FromUtf8(e.what()));
    }

    {
        std::scoped_lock lock(queue_mutex_);
        closing_ = true;
        hwnd_ = nullptr;
        commands_.clear();
        tasks_.clear();
    }
    ::DestroyWindow(hwnd);
    // Fails while another engine still uses the class; its own call cleans up.
    ::UnregisterClassW(kWindowClass, module);
}

void EngineThread::DrainQueues(EngineSession& session) {
    for (;;) {
        std::string command;
        std::vector<Task> tasks;
        {
            std::scoped_lock lock(queue_mutex_);
            tasks.swap(tasks_);
            if (!commands_.empty()) {
                command = std::move(commands_.front());
                commands_.pop_front();
            }
        }
        if (closing_ || (tasks.empty() && command.empty())) {
            return;
        }
        for (const Task& task : tasks) {
            task(session);
        }
        if (!command.empty()) {
            session.HandleCommand(command);
        }
    }
}

LRESULT CALLBACK EngineThread::WindowProc(HWND hwnd, UINT message, WPARAM wparam, LPARAM lparam) {
    if (message == WM_NCCREATE) {
        const auto* create = reinterpret_cast<const CREATESTRUCTW*>(lparam);
        ::SetWindowLongPtrW(hwnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(create->lpCreateParams));
    }
    auto* self = reinterpret_cast<EngineThread*>(::GetWindowLongPtrW(hwnd, GWLP_USERDATA));
    return self != nullptr ? self->HandleMessage(hwnd, message, wparam, lparam)
                           : ::DefWindowProcW(hwnd, message, wparam, lparam);
}

LRESULT EngineThread::HandleMessage(HWND hwnd, UINT message, WPARAM wparam, LPARAM lparam) {
    if (message != kWakeMessage && message != WM_TIMER && message != WM_HOTKEY) {
        return ::DefWindowProcW(hwnd, message, wparam, lparam);  // kStopMessage only wakes the loop
    }
    // COM and shell calls may pump messages. State must not change underneath
    // the code that made such a call, so nested messages wait: timers come
    // again, and the queues are drained when the outer message is done.
    if (session_ == nullptr || dispatching_) {
        return 0;
    }
    dispatching_ = true;
    // No C++ exception may unwind through the window manager.
    try {
        DrainQueues(*session_);
        if (message == WM_TIMER) {
            session_->OnTimer(wparam);
        } else if (message == WM_HOTKEY) {
            session_->OnHotkey(wparam);
        }
        DrainQueues(*session_);
    } catch (const std::exception& e) {
        log::Error(L"Engine error: {}", text::FromUtf8(e.what()));
    } catch (...) {
        log::Error(L"Engine error");
    }
    dispatching_ = false;
    return 0;
}

}  // namespace somike::engine
