// somike_engine.dll through its C ABI, the way the WinUI app uses it. The
// engine gets a temporary data folder without a live hotkey; no microphone is
// opened and nothing on the PC changes.
#include <gtest/gtest.h>
#include <nlohmann/json.hpp>

#include <chrono>
#include <condition_variable>
#include <fstream>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

#include "engine_test_hook.h"
#include "support/temp_folder.h"

namespace {

using nlohmann::json;
using namespace std::chrono_literals;

struct Api {
    decltype(&somike_abi_version) abi_version = nullptr;
    decltype(&somike_create_for_test) create = nullptr;
    decltype(&somike_post) post = nullptr;
    decltype(&somike_destroy) destroy = nullptr;
};

template <class T>
void Load(HMODULE module, const char* name, T& function) {
    function = reinterpret_cast<T>(::GetProcAddress(module, name));
    ASSERT_NE(function, nullptr) << name;
}

class EngineAbiTest : public ::testing::Test {
protected:
    void SetUp() override {
        std::ofstream(data.path() / L"settings.ini") << "live_hotkey=\n";
        wchar_t path[MAX_PATH];
        std::wstring dll(path, ::GetModuleFileNameW(nullptr, path, MAX_PATH));
        dll.resize(dll.find_last_of(L'\\') + 1);
        module = ::LoadLibraryW((dll + L"somike_engine.dll").c_str());
        ASSERT_NE(module, nullptr) << "somike_engine.dll not found next to the tests";
        Load(module, "somike_abi_version", api.abi_version);
        Load(module, "somike_create_for_test", api.create);
        Load(module, "somike_post", api.post);
        Load(module, "somike_destroy", api.destroy);
    }
    void TearDown() override {
        if (module != nullptr) {
            ::FreeLibrary(module);  // the engine left no thread or window class behind
        }
    }

    somike::test::TempFolder data;
    HMODULE module = nullptr;
    Api api;
};

// Collects the engine's messages.
class Inbox {
public:
    static void __cdecl OnEvent(const char* text, void* context) {
        auto* self = static_cast<Inbox*>(context);
        const std::scoped_lock lock(self->mutex_);
        self->messages_.push_back(json::parse(text));
        self->changed_.notify_all();
    }

    // The first message of this type, or null after 20 seconds.
    json WaitFor(const std::string& type) {
        std::unique_lock lock(mutex_);
        json found;
        changed_.wait_for(lock, 20s, [&] {
            for (const json& message : messages_) {
                if (message["type"] == type) {
                    found = message;
                    return true;
                }
            }
            return false;
        });
        return found;
    }
    std::size_t count() {
        const std::scoped_lock lock(mutex_);
        return messages_.size();
    }
    void Clear() {
        const std::scoped_lock lock(mutex_);
        messages_.clear();
    }

private:
    std::mutex mutex_;
    std::condition_variable changed_;
    std::vector<json> messages_;
};

TEST_F(EngineAbiTest, SendsEveryStateMessageOnceItIsReady) {
    EXPECT_EQ(api.abi_version(), SOMIKE_ENGINE_ABI);
    Inbox inbox;
    SomikeEngine* engine = api.create(&Inbox::OnEvent, &inbox, data.path().c_str());
    ASSERT_NE(engine, nullptr);
    std::this_thread::sleep_for(300ms);
    EXPECT_EQ(inbox.count(), 0u) << "nothing may be sent before \"ready\"";

    EXPECT_EQ(api.post(engine, R"({"cmd":"ready","hwnd":0})"), 1);
    const json state = inbox.WaitFor("state");
    ASSERT_TRUE(state.is_object());
    EXPECT_EQ(state["state"]["live"]["on"], false) << "live is always off at start";
    EXPECT_EQ(state["state"]["live"]["phase"], "off");
    EXPECT_EQ(state["state"]["injector"]["installed"], false) << "the test must not see a real ring";
    const json settings = inbox.WaitFor("app.settings");
    ASSERT_TRUE(settings.is_object());
    EXPECT_EQ(settings["settings"]["liveHotkey"]["vk"], 0);
    EXPECT_TRUE(inbox.WaitFor("mic.state").is_object());
    EXPECT_TRUE(inbox.WaitFor("sb.library").is_object());
    EXPECT_TRUE(inbox.WaitFor("sb.playing").is_object());
    api.destroy(engine);
}

TEST_F(EngineAbiTest, AnswersCommandsAndKeepsSettings) {
    Inbox inbox;
    SomikeEngine* engine = api.create(&Inbox::OnEvent, &inbox, data.path().c_str());
    ASSERT_NE(engine, nullptr);
    api.post(engine, R"({"cmd":"ready"})");
    ASSERT_TRUE(inbox.WaitFor("state").is_object());

    inbox.Clear();
    api.post(engine, "not json");
    api.post(engine, R"({"cmd":"no.such.command"})");
    api.post(engine, R"({"cmd":"setGain","value":"loud"})");
    api.post(engine, R"({"cmd":"setGain","value":1.5})");
    const json state = inbox.WaitFor("state");
    ASSERT_TRUE(state.is_object());
    EXPECT_DOUBLE_EQ(state["state"]["gain"].get<double>(), 1.5);

    // A plain letter would break typing: refused, and the old value is sent again.
    inbox.Clear();
    api.post(engine, R"({"cmd":"app.set","liveHotkey":{"vk":65,"mods":0,"label":"A"}})");
    const json toast = inbox.WaitFor("toast");
    ASSERT_TRUE(toast.is_object());
    EXPECT_EQ(toast["tone"], "err");
    const json settings = inbox.WaitFor("app.settings");
    ASSERT_TRUE(settings.is_object());
    EXPECT_EQ(settings["settings"]["liveHotkey"]["vk"], 0);

    api.post(engine, R"({"cmd":"setup.check"})");
    const json preflight = inbox.WaitFor("setup.preflight");
    ASSERT_TRUE(preflight.is_object());
    EXPECT_TRUE(preflight["usingMic"].is_array());

    // An unknown microphone is refused before any helper could start.
    api.post(engine, R"({"cmd":"uninstall","id":"\" --all"})");
    const json result = inbox.WaitFor("setup.result");
    ASSERT_TRUE(result.is_object());
    EXPECT_EQ(result["action"], "uninstall");
    EXPECT_EQ(result["id"], "\" --all");
    EXPECT_EQ(result["outcome"], "failed");
    api.destroy(engine);

    std::ifstream file(data.path() / L"settings.ini");
    const std::string saved((std::istreambuf_iterator<char>(file)), {});
    EXPECT_NE(saved.find("inject_gain=1.50"), std::string::npos) << saved;
}

TEST_F(EngineAbiTest, StartsAndStopsManyTimes) {
    for (int i = 0; i < 25; ++i) {
        Inbox inbox;
        SomikeEngine* engine = api.create(&Inbox::OnEvent, &inbox, data.path().c_str());
        ASSERT_NE(engine, nullptr);
        api.post(engine, R"({"cmd":"ready"})");
        if (i % 5 == 0) {
            ASSERT_TRUE(inbox.WaitFor("state").is_object());
        }
        api.destroy(engine);  // also right in the middle of starting
        const std::size_t before = inbox.count();
        std::this_thread::sleep_for(5ms);
        EXPECT_EQ(inbox.count(), before) << "no callback after somike_destroy";
    }
}

TEST_F(EngineAbiTest, DestroyWaitsForARunningCallback) {
    struct Slow {
        std::atomic<bool> inside{false};
        std::atomic<bool> finished{false};
    } slow;
    const auto on_event = [](const char*, void* context) {
        auto* self = static_cast<Slow*>(context);
        self->finished = false;
        self->inside = true;
        std::this_thread::sleep_for(200ms);
        self->finished = true;
    };
    SomikeEngine* engine = api.create(+on_event, &slow, data.path().c_str());
    ASSERT_NE(engine, nullptr);
    api.post(engine, R"({"cmd":"ready"})");
    while (!slow.inside) {
        std::this_thread::yield();
    }
    api.destroy(engine);
    EXPECT_TRUE(slow.finished);
}

TEST_F(EngineAbiTest, CanBeDestroyedFromInsideACallback) {
    struct Context {
        Api api;
        SomikeEngine* engine = nullptr;
        std::atomic<int> after{0};
        std::atomic<bool> destroyed{false};
    } context;
    context.api = api;
    const auto on_event = [](const char*, void* raw) {
        auto* self = static_cast<Context*>(raw);
        if (self->destroyed.exchange(true)) {
            ++self->after;
            return;
        }
        self->api.destroy(self->engine);
    };
    context.engine = api.create(+on_event, &context, data.path().c_str());
    ASSERT_NE(context.engine, nullptr);
    api.post(context.engine, R"({"cmd":"ready"})");
    for (int i = 0; i < 2000 && !context.destroyed; ++i) {
        std::this_thread::sleep_for(10ms);
    }
    EXPECT_TRUE(context.destroyed);
    std::this_thread::sleep_for(500ms);
    EXPECT_EQ(context.after, 0);
}

TEST_F(EngineAbiTest, RejectsBadArguments) {
    EXPECT_EQ(api.create(nullptr, nullptr, data.path().c_str()), nullptr);
    EXPECT_EQ(api.post(nullptr, "{}"), 0);
    api.destroy(nullptr);

    Inbox inbox;
    SomikeEngine* engine = api.create(&Inbox::OnEvent, &inbox, data.path().c_str());
    ASSERT_NE(engine, nullptr);
    EXPECT_EQ(api.post(engine, nullptr), 0);
    EXPECT_EQ(api.post(engine, std::string(5u << 20, 'x').c_str()), 0) << "oversized";
    api.destroy(engine);
}

}  // namespace
