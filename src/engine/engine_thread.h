// The thread behind one SomikeEngine handle: a single-threaded apartment with a
// message loop and a hidden message-only window (global hotkeys, timers).
// Everything the engine does to its state happens on this thread; other
// threads only queue commands and tasks.
#pragma once

#include <windows.h>

#include <atomic>
#include <deque>
#include <functional>
#include <memory>
#include <mutex>
#include <string>
#include <string_view>
#include <thread>
#include <vector>

#include "somike_engine.h"

namespace somike::engine {

class EngineSession;

struct EnginePaths {
    std::wstring settings;    // file
    std::wstring soundboard;  // folder
    std::wstring data;        // folder with the log
};

class EngineThread : public std::enable_shared_from_this<EngineThread> {
public:
    using Task = std::function<void(EngineSession&)>;

    static constexpr std::size_t kMaxCommandBytes = 4u << 20;
    static constexpr std::size_t kMaxQueuedCommands = 4096;

    // Waits until the thread and its window exist. nullptr on failure.
    [[nodiscard]] static std::shared_ptr<EngineThread> Start(SomikeEventFn on_event, void* context,
                                                             EnginePaths paths);

    EngineThread(SomikeEventFn on_event, void* context, EnginePaths paths);
    ~EngineThread() = default;
    EngineThread(const EngineThread&) = delete;
    EngineThread& operator=(const EngineThread&) = delete;

    // Any thread. False once the engine is closing, or for an oversized command.
    bool Post(std::string_view command);
    // Any thread: runs `task` on the engine thread, or drops it when closing.
    void Run(Task task);

    // Ends the thread; no callback runs after this returns. Called from inside a
    // callback (on the engine thread itself) it returns at once and the thread
    // ends by itself. A thread that is stuck in Windows for more than a few
    // seconds is left behind, silenced, rather than blocking the app's exit.
    void Shutdown();

    // Engine thread: hands one message to the app.
    void Emit(const std::string& json);

private:
    void Main(const std::function<void(bool)>& started);
    void DrainQueues(EngineSession& session);
    void Wake() const noexcept;
    LRESULT HandleMessage(HWND hwnd, UINT message, WPARAM wparam, LPARAM lparam);
    static LRESULT CALLBACK WindowProc(HWND hwnd, UINT message, WPARAM wparam, LPARAM lparam);

    const SomikeEventFn on_event_;
    void* const context_;
    const EnginePaths paths_;

    std::thread thread_;
    std::atomic<DWORD> thread_id_{0};
    std::atomic<bool> closing_{false};
    std::mutex callback_mutex_;  // held while the app's callback runs

    std::mutex queue_mutex_;
    std::deque<std::string> commands_;
    std::vector<Task> tasks_;
    HWND hwnd_ = nullptr;

    EngineSession* session_ = nullptr;  // engine thread only
    bool dispatching_ = false;          // engine thread only: see HandleMessage
};

// Keeps this DLL loaded until the process ends, for a thread nobody waits for.
void PinModule() noexcept;

}  // namespace somike::engine
