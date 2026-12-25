// The soundboard's shortcuts next to the one that turns live on and off.
#include "soundboard.h"

#include <gtest/gtest.h>

#include <filesystem>
#include <fstream>

#include "somike/core/router.h"
#include "support/temp_folder.h"

namespace somike::app {
namespace {

TEST(Soundboard, TheLiveShortcutIsNotAvailableForSounds) {
    const test::TempFolder folder;
    std::filesystem::create_directory(folder.path() / L"Soundboard");
    std::ofstream(folder.path() / L"Soundboard" / L"library.json")
        << R"({"sounds":[{"id":"aaaaaaaaaaaa","name":"Horn","file":"horn.mp3"}]})";
    core::Router router;
    Soundboard board((folder.path() / L"Soundboard").wstring(), router);
    ASSERT_NE(board.Find("aaaaaaaaaaaa"), nullptr);

    const Hotkey live{'M', core::kModControl | core::kModAlt, "Ctrl+Alt+M"};
    board.SetReservedHotkey(live);
    EXPECT_NE(board.SetHotkey("aaaaaaaaaaaa", live), "");
    EXPECT_NE(board.SetStopHotkey(live), "");
    EXPECT_TRUE(board.Find("aaaaaaaaaaaa")->hotkey.empty());

    // Free again once live uses another key; then live cannot take it back silently.
    board.SetReservedHotkey({0x78, 0, "F9"});
    EXPECT_EQ(board.SetHotkey("aaaaaaaaaaaa", live), "");
    EXPECT_NE(board.HotkeyOwner(live).find("Horn"), std::string::npos);
    EXPECT_EQ(board.HotkeyOwner({0x79, 0, "F10"}), "");
}

}  // namespace
}  // namespace somike::app
