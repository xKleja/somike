// Only the reading of error codes: no microphone is opened here.
#include "somike/core/mic_probe.h"

#include <audioclient.h>

#include <gtest/gtest.h>

namespace somike::core {
namespace {

using installer::MicTest;

TEST(MicProbe, OnlyBlamesTheEffectsForWhatTheyCanCause) {
    EXPECT_EQ(ClassifyOpenResult(S_OK), MicTest::Opens);
    EXPECT_EQ(ClassifyOpenResult(static_cast<HRESULT>(0x887C003A)), MicTest::Fails);  // seen after a half setup
    EXPECT_EQ(ClassifyOpenResult(AUDCLNT_E_SERVICE_NOT_RUNNING), MicTest::Fails);
    EXPECT_EQ(ClassifyOpenResult(E_ACCESSDENIED), MicTest::Unknown);  // privacy settings
    EXPECT_EQ(ClassifyOpenResult(AUDCLNT_E_DEVICE_IN_USE), MicTest::Unknown);
    EXPECT_EQ(ClassifyOpenResult(AUDCLNT_E_RAW_MODE_UNSUPPORTED), MicTest::Unknown);
    EXPECT_EQ(ClassifyOpenResult(HRESULT_FROM_WIN32(ERROR_NOT_FOUND)), MicTest::Unknown);  // unplugged
}

}  // namespace
}  // namespace somike::core
