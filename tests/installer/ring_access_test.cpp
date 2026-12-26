#include "somike/installer/ring_access.h"

#include <windows.h>
#include <sddl.h>

#include <gtest/gtest.h>

#include <filesystem>
#include <fstream>

#include "somike/common/unique_handle.h"
#include "support/temp_folder.h"

namespace somike::installer {
namespace {

const std::wstring kUser = L"S-1-5-21-1004336348-1177238915-682003330-1001";
const std::wstring kEntraUser = L"S-1-12-1-1111111111-2222222222-3333333333-1234567890";
const std::wstring kAudio = L"S-1-5-80-2676549577-1911656217-2625096541-4178041876-1366760775";

win32::UniqueFileHandle Open(const std::filesystem::path& path, DWORD flags = 0) {
    return win32::UniqueFileHandle(::CreateFileW(path.c_str(), READ_CONTROL | FILE_READ_ATTRIBUTES,
                                                 FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr,
                                                 OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT | flags, nullptr));
}

// Creates a file with this DACL; the owner stays the test user, so no rights are needed.
void CreateWithDacl(const std::filesystem::path& path, std::wstring sddl) {
    sddl = sddl.substr(sddl.find(L"D:"));
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    ASSERT_TRUE(::ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl.c_str(), SDDL_REVISION_1, &descriptor,
                                                                       nullptr));
    SECURITY_ATTRIBUTES security{sizeof(security), descriptor, FALSE};
    const win32::UniqueFileHandle file(::CreateFileW(path.c_str(), GENERIC_WRITE, 0, &security, CREATE_NEW,
                                                     FILE_ATTRIBUTE_NORMAL, nullptr));
    ::LocalFree(descriptor);
    ASSERT_TRUE(file);
}

TEST(RingAccess, OnlyRealAccountsCanBeGranted) {
    EXPECT_TRUE(IsAccountSid(kUser));
    EXPECT_TRUE(IsAccountSid(kEntraUser));
    for (const wchar_t* sid : {L"", L"S-1-1-0", L"S-1-5-4", L"S-1-5-11", L"S-1-5-32-545", L"S-1-5-21-1-2-3",
                               L"S-1-5-21-1-2-3-4-5", L"S-1-5-21-1-2-3-1001)(A;;FA;;;WD", L"WD", L"S-1-5-21-a-b-c-d"}) {
        EXPECT_FALSE(IsAccountSid(sid)) << sid;
    }
}

TEST(RingAccess, TheRingIsClosedToEverybodyElse) {
    const std::wstring sddl = RingFileSddl({kUser, kEntraUser}, kAudio);
    EXPECT_NE(sddl.find(L"(A;;FRFW;;;" + kUser + L")"), std::wstring::npos);
    EXPECT_NE(sddl.find(L"(A;;FRFW;;;" + kEntraUser + L")"), std::wstring::npos);
    EXPECT_NE(sddl.find(L"(A;;FRFW;;;" + kAudio + L")"), std::wstring::npos);
    EXPECT_NE(sddl.find(L"D:P("), std::wstring::npos) << "nothing is inherited";
    for (const wchar_t* group : {L";;;IU)", L";;;BU)", L";;;WD)", L";;;AU)"}) {
        EXPECT_EQ(sddl.find(group), std::wstring::npos) << group;
    }
}

TEST(RingAccess, ReadsBackWhoHasAccess) {
    const test::TempFolder folder;
    CreateWithDacl(folder.path() / L"ring", RingFileSddl({kUser, kEntraUser}, kAudio) + L"(A;;FR;;;OW)");
    EXPECT_EQ(GrantedAccounts(Open(folder.path() / L"ring").get()), (std::vector<std::wstring>{kUser, kEntraUser}));
    EXPECT_FALSE(GrantsInteractiveUsers(folder.path() / L"ring"));

    CreateWithDacl(folder.path() / L"old", L"D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFW;;;LS)(A;;FRFW;;;IU)");
    EXPECT_TRUE(GrantsInteractiveUsers(folder.path() / L"old"));
    EXPECT_FALSE(GrantsInteractiveUsers(folder.path() / L"missing"));
}

TEST(RingAccess, LinksAreNotPlainFiles) {
    const test::TempFolder folder;
    std::ofstream(folder.path() / L"file") << "x";
    EXPECT_TRUE(IsPlainFile(Open(folder.path() / L"file").get()));
    ASSERT_TRUE(::CreateHardLinkW((folder.path() / L"hard").c_str(), (folder.path() / L"file").c_str(), nullptr));
    EXPECT_FALSE(IsPlainFile(Open(folder.path() / L"hard").get()));

    std::filesystem::create_directory(folder.path() / L"target");
    const std::wstring junction = L"mklink /J \"" + (folder.path() / L"junction").wstring() + L"\" \"" +
                                  (folder.path() / L"target").wstring() + L"\" >nul";
    ASSERT_EQ(::_wsystem(junction.c_str()), 0);
    EXPECT_FALSE(IsPlainFile(Open(folder.path() / L"junction", FILE_FLAG_BACKUP_SEMANTICS).get()));
    ::RemoveDirectoryW((folder.path() / L"junction").c_str());
}

}  // namespace
}  // namespace somike::installer
