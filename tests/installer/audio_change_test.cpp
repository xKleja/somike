// Setup, removal and updates against a fake PC. No service is asked and no
// microphone is opened.
#include "somike/installer/audio_change.h"

#include <gtest/gtest.h>

#include <map>
#include <string>

#include "somike/installer/audio_pause.h"
#include "somike/installer/change_text.h"

namespace somike::installer {
namespace {

// A PC with one microphone. `config` is what is written, `engine` what Windows
// Audio runs with.
class FakePc final : public IAudioChange {
public:
    std::string config = "original";
    std::string engine = "original";
    std::string target = "somike";
    std::string original = "original";
    std::map<std::string, bool> opens = {{"original", true}, {"somike", true}, {"old somike", true}};
    bool stops = true;
    int starts_left = 100;
    bool apply_works = true;
    bool undo_works = true;
    bool running = true;
    int pauses = 0;
    bool wrote_while_running = false;

    MicTest Test() override {
        if (!running) return MicTest::Fails;
        return opens[engine] && config == engine ? MicTest::Opens : MicTest::Fails;
    }
    HRESULT Stop() override {
        if (!stops) return E_FAIL;
        running = false;
        ++pauses;
        return S_OK;
    }
    HRESULT Start() override {
        if (starts_left-- <= 0) return E_FAIL;
        running = true;
        engine = config;
        return S_OK;
    }
    HRESULT Apply() override {
        before_ = config;
        return Write(apply_works ? target : "half", apply_works);
    }
    HRESULT Undo() override { return Write(undo_works ? before_ : config, undo_works); }
    bool CanUndo() override { return config != before_; }
    bool CanReset() override { return config != original; }
    HRESULT Reset() override { return Write(original, true); }

private:
    HRESULT Write(const std::string& value, bool works) {
        wrote_while_running = wrote_while_running || running;
        config = value;
        return works ? S_OK : E_FAIL;
    }
    std::string before_ = config;
};

TEST(AudioChange, WritesOnlyWhileWindowsAudioIsStopped) {
    FakePc pc;
    EXPECT_EQ(RunAudioChange(pc), ChangeResult::Done);
    EXPECT_EQ(pc.engine, "somike");
    EXPECT_EQ(pc.pauses, 1);
    EXPECT_FALSE(pc.wrote_while_running);
}

// The first real use: a Realtek service kept Windows Audio running.
TEST(AudioChange, NothingIsWrittenWhenWindowsAudioCannotBeStopped) {
    FakePc pc;
    pc.stops = false;
    EXPECT_EQ(RunAudioChange(pc), ChangeResult::NotStarted);
    EXPECT_EQ(pc.config, "original");
    EXPECT_TRUE(pc.running);
}

TEST(AudioChange, AFailedWriteIsTakenBack) {
    FakePc pc;
    pc.apply_works = false;
    EXPECT_EQ(RunAudioChange(pc), ChangeResult::NotApplied);
    EXPECT_EQ(pc.engine, "original");
    EXPECT_EQ(pc.Test(), MicTest::Opens);
}

TEST(AudioChange, IfWindowsAudioDoesNotStartTheOldSettingsWaitForTheRestart) {
    FakePc pc;
    pc.starts_left = 0;
    EXPECT_EQ(RunAudioChange(pc), ChangeResult::NeedsReboot);
    EXPECT_EQ(pc.config, "original");
}

TEST(AudioChange, AMicrophoneThatDoesNotOpenGetsItsSettingsBack) {
    FakePc pc;
    pc.opens["somike"] = false;
    EXPECT_EQ(RunAudioChange(pc), ChangeResult::Undone);
    EXPECT_EQ(pc.engine, "original");
    EXPECT_EQ(pc.Test(), MicTest::Opens);
    EXPECT_FALSE(pc.wrote_while_running);
}

TEST(AudioChange, ARepairThatDoesNotHelpTakesSomikeOff) {
    FakePc pc;
    pc.config = pc.engine = "old somike";
    pc.opens["old somike"] = pc.opens["somike"] = false;
    EXPECT_EQ(RunAudioChange(pc), ChangeResult::Reset);
    EXPECT_EQ(pc.engine, "original");
    EXPECT_EQ(pc.Test(), MicTest::Opens);
}

TEST(AudioChange, AnUpdateOfTheEffectThatBreaksTheMicrophoneTakesSomikeOff) {
    FakePc pc;
    pc.config = pc.engine = pc.target = "somike";
    int tests = 0;
    // The settings stay the same; only the program behind them is new.
    class Update final : public IAudioChange {
    public:
        Update(FakePc& pc, int& tests) : pc_(pc), tests_(tests) {}
        MicTest Test() override {
            if (tests_++ == 1) pc_.opens["somike"] = false;
            if (tests_ > 1 && pc_.engine == "somike") return MicTest::Fails;
            return pc_.Test();
        }
        HRESULT Stop() override { return pc_.Stop(); }
        HRESULT Start() override { return pc_.Start(); }
        HRESULT Apply() override { return S_OK; }
        HRESULT Undo() override { return S_OK; }
        bool CanUndo() override { return false; }
        bool CanReset() override { return pc_.CanReset(); }
        HRESULT Reset() override { return pc_.Reset(); }

    private:
        FakePc& pc_;
        int& tests_;
    } update(pc, tests);
    EXPECT_EQ(RunAudioChange(update), ChangeResult::Reset);
    EXPECT_EQ(pc.engine, "original");
    EXPECT_EQ(pc.pauses, 2);
}

TEST(AudioChange, AMicrophoneThatNeverOpensEndsWithoutSomike) {
    FakePc pc;
    pc.opens["original"] = pc.opens["somike"] = false;
    EXPECT_EQ(RunAudioChange(pc), ChangeResult::Broken);
    EXPECT_EQ(pc.engine, "original");
}

TEST(AudioChange, RemovalThatBreaksTheMicrophoneIsTakenBack) {
    FakePc pc;
    pc.config = pc.engine = "somike";
    pc.target = "original";
    pc.opens["original"] = false;
    EXPECT_EQ(RunAudioChange(pc), ChangeResult::Undone);
    EXPECT_EQ(pc.engine, "somike");
    EXPECT_EQ(pc.Test(), MicTest::Opens);
}

TEST(AudioChange, SettingsThatCannotBePutBackAreReported) {
    FakePc pc;
    pc.opens["somike"] = false;
    pc.undo_works = false;
    EXPECT_EQ(RunAudioChange(pc), ChangeResult::Incomplete);
    EXPECT_TRUE(pc.running);
}

// Every combination: unless the result says otherwise, the microphone opens
// and Windows Audio runs with what is written.
TEST(AudioChange, NoFailureLeavesAMicrophoneThatDoesNotOpen) {
    for (int bits = 0; bits < 64; ++bits) {
        for (const int starts : {0, 1, 2, 100}) {
            FakePc pc;
            if ((bits & 1) != 0) pc.config = pc.engine = "old somike";
            pc.opens["old somike"] = (bits & 2) == 0;
            pc.opens["somike"] = (bits & 4) == 0;
            pc.stops = (bits & 8) == 0;
            pc.apply_works = (bits & 16) == 0;
            if ((bits & 32) != 0) pc.target = "original";
            pc.starts_left = starts;
            const bool opened = pc.Test() == MicTest::Opens;
            const ChangeResult result = RunAudioChange(pc);
            SCOPED_TRACE(std::to_string(bits) + " starts " + std::to_string(starts));
            EXPECT_NE(result, ChangeResult::Broken) << "it always opens with the original settings";
            if (result == ChangeResult::NeedsReboot) {
                EXPECT_TRUE(pc.config == "original" || pc.config == "old somike");
            } else {
                EXPECT_TRUE(pc.running);
                EXPECT_EQ(pc.config, pc.engine);
                if (opened || result == ChangeResult::Done || result == ChangeResult::Reset) {
                    EXPECT_EQ(pc.Test(), MicTest::Opens);
                }
            }
        }
    }
}

TEST(MicJudge, ComparesWithTheStateBefore) {
    constexpr auto kOpens = MicTest::Opens;
    constexpr auto kFails = MicTest::Fails;
    constexpr auto kUnknown = MicTest::Unknown;
    const auto judge = [](std::vector<MicOpens> before, std::vector<MicOpens> after) {
        MicJudge j;
        (void)j.Judge(before);
        return j.Judge(after);
    };
    EXPECT_EQ(MicJudge{}.Judge({{kFails, kFails}}), kFails);
    EXPECT_EQ(MicJudge{}.Judge({{kUnknown, kUnknown}}), kUnknown);
    EXPECT_EQ(judge({{kOpens, kOpens}}, {{kOpens, kOpens}}), kOpens);
    EXPECT_EQ(judge({{kOpens, kOpens}}, {{kFails, kFails}}), kFails);
    EXPECT_EQ(judge({{kOpens, kOpens}}, {{kOpens, kFails}}), kFails) << "raw mode broke";
    EXPECT_EQ(judge({{kOpens, kFails}}, {{kOpens, kFails}}), kOpens) << "raw mode never worked";
    EXPECT_EQ(judge({{kFails, kFails}}, {{kFails, kFails}}), kFails);
    EXPECT_EQ(judge({{kFails, kFails}, {kOpens, kOpens}}, {{kFails, kFails}, {kOpens, kOpens}}), kOpens)
        << "the other microphone was broken before";
    EXPECT_EQ(judge({{kOpens, kOpens}}, {{kUnknown, kUnknown}}), kUnknown) << "e.g. another app took it";
    EXPECT_EQ(judge({{kUnknown, kUnknown}}, {{kFails, kFails}}), kFails);
}

TEST(ChangeText, EveryOutcomeIsASentenceForTheUser) {
    for (const auto result : {ChangeResult::Done, ChangeResult::NotStarted, ChangeResult::NotApplied,
                              ChangeResult::Undone, ChangeResult::Reset, ChangeResult::Broken,
                              ChangeResult::NeedsReboot, ChangeResult::Incomplete}) {
        for (const ChangeTexts& texts : {InstallTexts(), UninstallTexts(), ReloadTexts()}) {
            const std::wstring text = Explain(result, texts, L"the service X keeps Windows Audio running", {});
            EXPECT_TRUE(text.ends_with(L".")) << static_cast<int>(result);
            EXPECT_EQ(text.find(L'\n'), std::wstring::npos) << "the app shows the last line only";
        }
    }
    const std::wstring lost = Explain(ChangeResult::Done, InstallTexts(), L"", {L"RtkAudioUniversalService"});
    EXPECT_NE(lost.find(L"Restart your PC"), std::wstring::npos);
    EXPECT_NE(lost.find(L"RtkAudioUniversalService"), std::wstring::npos);
}

}  // namespace
}  // namespace somike::installer
