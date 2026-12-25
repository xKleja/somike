// Stopping and starting Windows Audio against fake services and a fake clock.
#include "somike/installer/audio_pause.h"

#include <gtest/gtest.h>

#include <algorithm>
#include <map>

namespace somike::installer {
namespace {

constexpr std::uint64_t kNever = ~0ull;

struct FakeService {
    std::vector<std::wstring> dependents;  // direct ones
    ServiceState state = ServiceState::Running;
    bool accepts_stop = true;
    bool disabled = false;
    bool access = true;
    std::uint64_t stop_ms = 100;
    std::uint64_t start_ms = 100;
    int failing_starts = 0;
    std::uint64_t due = 0;  // end of Stopping/Starting
};

class FakeServices final : public IServiceControl {
public:
    std::map<std::wstring, FakeService> services;
    std::vector<std::wstring> log;
    std::uint64_t now = 1000;
    std::uint64_t silent_ms = 0;  // how long Windows Audio did not run

    HRESULT Query(const std::wstring& name, ServiceInfo& info) override {
        FakeService& s = services.at(name);
        if (!s.access) return E_ACCESSDENIED;
        if (s.due != kNever && now >= s.due) {
            if (s.state == ServiceState::Stopping) s.state = ServiceState::Stopped;
            if (s.state == ServiceState::Starting) s.state = ServiceState::Running;
        }
        info = {s.state, s.accepts_stop, s.disabled};
        return S_OK;
    }
    HRESULT Dependents(const std::wstring& name, std::vector<std::wstring>& names) override {
        names.clear();
        for (const std::wstring& dependent : services.at(name).dependents) {
            if (services.at(dependent).state != ServiceState::Stopped) names.push_back(dependent);
        }
        return S_OK;
    }
    HRESULT RequestStop(const std::wstring& name) override {
        FakeService& s = services.at(name);
        for (const std::wstring& dependent : s.dependents) {
            if (services.at(dependent).state != ServiceState::Stopped) {
                return HRESULT_FROM_WIN32(ERROR_DEPENDENT_SERVICES_RUNNING);
            }
        }
        log.push_back(L"stop " + name);
        s.state = ServiceState::Stopping;
        s.due = s.stop_ms == kNever ? kNever : now + s.stop_ms;
        return S_OK;
    }
    HRESULT RequestStart(const std::wstring& name) override {
        FakeService& s = services.at(name);
        if (s.failing_starts > 0) {
            --s.failing_starts;
            return E_FAIL;
        }
        log.push_back(L"start " + name);
        s.state = ServiceState::Starting;
        s.due = now + s.start_ms;
        return S_OK;
    }
    std::uint64_t NowMs() override { return now; }
    void Sleep(std::uint32_t ms) override {
        now += ms;
        if (services.at(kAudioService).state != ServiceState::Running) silent_ms += ms;
    }
};

class AudioPauseTest : public ::testing::Test {
protected:
    void SetUp() override {
        fake.services[kAudioService].dependents = {L"Realtek"};
        fake.services[L"Realtek"].dependents = {L"Helper"};
        fake.services[L"Helper"];
    }
    bool AllRunning() {
        return std::ranges::all_of(fake.services, [&](const auto& s) {
            ServiceInfo info;
            return SUCCEEDED(fake.Query(s.first, info)) && info.state == ServiceState::Running;
        });
    }

    FakeServices fake;
    Report report;
};

TEST_F(AudioPauseTest, StopsIndirectDependentsFirstAndStartsThemLast) {
    AudioPause pause(fake, report);
    ASSERT_EQ(pause.Stop(), S_OK);
    ASSERT_EQ(pause.Start(), S_OK);
    EXPECT_EQ(fake.log, (std::vector<std::wstring>{L"stop Helper", L"stop Realtek", L"stop Audiosrv",
                                                   L"start Audiosrv", L"start Realtek", L"start Helper"}));
    EXPECT_TRUE(AllRunning());
    EXPECT_TRUE(pause.lost().empty());
    EXPECT_LE(fake.silent_ms, 400u);
}

TEST_F(AudioPauseTest, StopsNothingUnlessEverythingCanBeStopped) {
    for (int problem = 0; problem < 4; ++problem) {
        SetUp();
        FakeService& helper = fake.services[L"Realtek"];
        helper.accepts_stop = problem != 0;
        helper.disabled = problem == 1;  // it could not be started again
        helper.access = problem != 2;    // a protected service
        if (problem == 3) {
            helper.state = ServiceState::Starting;
            helper.due = kNever;
        }
        AudioPause pause(fake, report);
        EXPECT_NE(pause.Stop(), S_OK) << problem;
        EXPECT_TRUE(fake.log.empty()) << problem;
        EXPECT_NE(pause.reason().find(L"Realtek"), std::wstring::npos) << problem;
        fake.services.clear();
    }
}

TEST_F(AudioPauseTest, AServiceThatHangsWhileStoppingDoesNotSilenceThePc) {
    fake.services[L"Realtek"].stop_ms = 7000;  // longer than we wait, but it ends
    AudioPause pause(fake, report);
    EXPECT_NE(pause.Stop(), S_OK);
    EXPECT_EQ(fake.silent_ms, 0u);
    EXPECT_TRUE(AllRunning()) << "it runs again although it stopped late";
    EXPECT_TRUE(pause.lost().empty());
}

TEST_F(AudioPauseTest, WaitsForAServiceThatIsAlreadyStopping) {
    fake.services[L"Helper"].state = ServiceState::Stopping;
    fake.services[L"Helper"].due = fake.now + 300;
    fake.services[L"Helper"].accepts_stop = false;
    AudioPause pause(fake, report);
    EXPECT_EQ(pause.Stop(), S_OK);
    EXPECT_EQ(pause.Start(), S_OK);
}

TEST_F(AudioPauseTest, KeepsTryingToStartWindowsAudio) {
    fake.services[kAudioService].failing_starts = 5;
    AudioPause pause(fake, report);
    ASSERT_EQ(pause.Stop(), S_OK);
    EXPECT_EQ(pause.Start(), S_OK);
    EXPECT_TRUE(AllRunning());
}

TEST_F(AudioPauseTest, NamesWhatDidNotComeBack) {
    fake.services[L"Realtek"].failing_starts = 1000;
    AudioPause pause(fake, report);
    ASSERT_EQ(pause.Stop(), S_OK);
    EXPECT_EQ(pause.Start(), S_OK) << "sound works";
    EXPECT_EQ(pause.lost(), (std::vector<std::wstring>{L"Realtek"}));
    EXPECT_FALSE(report.empty());
}

TEST_F(AudioPauseTest, GivesUpOnWindowsAudioAfterItsTimeLimit) {
    fake.services[kAudioService].failing_starts = 1000;
    AudioPause pause(fake, report);
    ASSERT_EQ(pause.Stop(), S_OK);
    const std::uint64_t start = fake.now;
    EXPECT_NE(pause.Start(), S_OK);
    EXPECT_LE(fake.now - start, AudioPause::kAudioStartTimeoutMs + 1000);
    EXPECT_EQ(pause.lost().size(), 2u);
}

TEST_F(AudioPauseTest, SoundComesBackWhenTheOwnerForgets) {
    {
        AudioPause pause(fake, report);
        ASSERT_EQ(pause.Stop(), S_OK);
    }
    EXPECT_TRUE(AllRunning());
}

TEST_F(AudioPauseTest, StartsWindowsAudioEvenIfItWasNotRunning) {
    for (auto& [name, service] : fake.services) {
        service.state = ServiceState::Stopped;
    }
    AudioPause pause(fake, report);
    ASSERT_EQ(pause.Stop(), S_OK);
    EXPECT_EQ(pause.Start(), S_OK);
    EXPECT_EQ(fake.services[kAudioService].state, ServiceState::Running);
    EXPECT_EQ(fake.services[L"Realtek"].state, ServiceState::Stopped) << "it did not run before";
}

}  // namespace
}  // namespace somike::installer
