// The producer side against a ring file in a temporary folder. Only sounds are
// played, so nothing is captured and no audio device is opened.
#include "somike/core/router.h"

#include <gtest/gtest.h>

#include <fstream>
#include <memory>
#include <thread>
#include <vector>

#include "somike/common/mapped_file.h"
#include "somike/common/ring_path.h"
#include "somike/dsp/dead_man_switch.h"
#include "somike/dsp/ring_writer.h"
#include "somike/dsp/voice_mixer.h"
#include "somike/protocol/shared_ring.h"
#include "support/temp_folder.h"

namespace somike::core {
namespace {

using namespace std::chrono_literals;

TEST(DeadManSwitch, TripsOnlyAfterTheTimeout) {
    dsp::DeadManSwitch control(5000);
    control.KeepAlive(1000);
    EXPECT_TRUE(control.Alive(1000));
    EXPECT_TRUE(control.Alive(6000));
    EXPECT_FALSE(control.Alive(6001));
    control.KeepAlive(7000);
    EXPECT_TRUE(control.Alive(6990));  // another thread's slightly older clock reading
    EXPECT_TRUE(control.Alive(7001));
}

class RouterTest : public ::testing::Test {
protected:
    void SetUp() override {
        std::ofstream(paths::RingFile(), std::ios::binary)
            << std::string(protocol::kRegionBytes, '\0');
        ASSERT_EQ(ring.Open(paths::RingFile(), protocol::kRegionBytes, win32::MappedFile::Access::ReadOnly), S_OK);
        auto clip = std::make_shared<dsp::Clip>();
        clip->samples.assign(protocol::kSampleRate * 2 * 10, 0.1f);  // 10 s
        mixer.Play(1, clip, 1.0f);
    }

    bool WaitForStreaming(bool streaming) {
        for (int i = 0; i < 300; ++i) {
            if (dsp::InspectRing(ring.bytes()).producer_streaming == streaming) {
                return true;
            }
            std::this_thread::sleep_for(10ms);
        }
        return false;
    }

    test::TempFolder data;
    win32::MappedFile ring;
    dsp::VoiceMixer mixer;
};

TEST_F(RouterTest, AHungAppStopsSendingAndContinuesWhenItAnswersAgain) {
    Router router(300);
    router.SetSoundSource(&mixer);
    ASSERT_EQ(router.KickSoundSource(), S_OK);
    ASSERT_TRUE(WaitForStreaming(true));

    // Nobody calls KeepAlive() any more.
    ASSERT_TRUE(WaitForStreaming(false));
    const std::uint64_t written = dsp::InspectRing(ring.bytes()).write_frame;
    std::this_thread::sleep_for(100ms);
    EXPECT_EQ(dsp::InspectRing(ring.bytes()).write_frame, written);

    router.KeepAlive();
    EXPECT_TRUE(WaitForStreaming(true));
    router.SetSoundSource(nullptr);
}

TEST_F(RouterTest, ExitEndsTheSessionEvenWhileASoundPlays) {
    {
        Router router;
        router.SetSoundSource(&mixer);
        ASSERT_EQ(router.KickSoundSource(), S_OK);
        ASSERT_TRUE(WaitForStreaming(true));
        router.SetSoundSource(nullptr);
    }
    EXPECT_FALSE(dsp::InspectRing(ring.bytes()).producer_streaming);
}

}  // namespace
}  // namespace somike::core
