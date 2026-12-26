#include "somike/core/hotkey.h"

#include <gtest/gtest.h>

namespace somike::core {
namespace {

TEST(Hotkey, HotkeysThatWouldBreakTypingAreRefused) {
    EXPECT_FALSE(IsAllowedHotkey('A', 0));
    EXPECT_FALSE(IsAllowedHotkey('A', kModShift));
    EXPECT_FALSE(IsAllowedHotkey(0x20, 0));                      // Space
    EXPECT_TRUE(IsAllowedHotkey('A', kModControl));
    EXPECT_TRUE(IsAllowedHotkey('1', kModAlt | kModShift));
    EXPECT_TRUE(IsAllowedHotkey(0x7C, 0));                       // F13
    EXPECT_TRUE(IsAllowedHotkey(0x61, 0));                       // Num 1
    EXPECT_TRUE(IsAllowedHotkey(0x13, 0));                       // Pause
    EXPECT_FALSE(IsAllowedHotkey(0x11, kModControl));            // Ctrl alone
    EXPECT_FALSE(IsAllowedHotkey(0x01, kModControl));            // mouse button
    EXPECT_FALSE(IsAllowedHotkey('A', 0x10));                    // unknown modifier bit
}

}  // namespace
}  // namespace somike::core
