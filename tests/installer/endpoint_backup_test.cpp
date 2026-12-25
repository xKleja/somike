// Installing on a microphone and going back to exactly the earlier state. The
// registry is a private hive in a temporary file that stands in for
// HKEY_LOCAL_MACHINE inside this process: the real one is never touched.
#include "somike/installer/endpoint_backup.h"

#include <windows.h>

#include <gtest/gtest.h>

#include <map>

#include "somike/common/strings.h"
#include "somike/installer/system_install.h"
#include "somike/protocol/apo_identity.h"
#include "support/temp_folder.h"

namespace somike::installer {
namespace {

const std::optional<reg::RawValue> kNone;
const std::optional<reg::RawValue> kOne = reg::MakeDword(1);
const std::optional<reg::RawValue> kZero = reg::MakeDword(0);
const std::optional<reg::RawValue> kTwo = reg::MakeDword(2);

TEST(EndpointBackup, RestoresOnlyWhatIsStillOurs) {
    const BackupEntry entry{L"v", kOne, kZero};
    EXPECT_EQ(DecideRestore(entry, kZero), RestoreAction::Restore);
    EXPECT_EQ(DecideRestore(entry, kOne), RestoreAction::Nothing);  // restored before, or never written
    EXPECT_EQ(DecideRestore(entry, kTwo), RestoreAction::KeepForeign);
    EXPECT_EQ(DecideRestore(entry, kNone), RestoreAction::KeepForeign);

    const BackupEntry removed{L"v", kOne, kNone};  // e.g. the effect pack
    EXPECT_EQ(DecideRestore(removed, kNone), RestoreAction::Restore);
    EXPECT_EQ(DecideRestore(removed, kOne), RestoreAction::Nothing);  // Windows brought it back itself
}

TEST(EndpointBackup, RepairKeepsTheFirstOriginal) {
    const std::vector<BackupEntry> merged =
        MergeBackup({{L"a", kOne, kZero}, {L"b", kNone, kTwo}}, {{L"a", kTwo, kZero}, {L"c", kNone, kOne}},
                    PlanStatus::AlreadyInstalled);
    EXPECT_EQ(merged, (std::vector<BackupEntry>{{L"a", kOne, kZero}, {L"c", kNone, kOne}, {L"b", kNone, kTwo}}));
}

TEST(EndpointBackup, ReinstallationTrustsAnOriginalOnlyIfNobodyChangedTheValue) {
    const std::vector<BackupEntry> merged =
        MergeBackup({{L"a", kOne, kZero}, {L"b", kOne, kZero}}, {{L"a", kZero, kTwo}, {L"b", kTwo, kZero}},
                    PlanStatus::Ready);
    EXPECT_EQ(merged, (std::vector<BackupEntry>{{L"a", kOne, kTwo}, {L"b", kTwo, kZero}}));
}

class EndpointRegistryTest : public ::testing::Test {
protected:
    void SetUp() override {
        ASSERT_EQ(::RegLoadAppKeyW((folder.path() / L"hive.dat").c_str(), &hive, KEY_ALL_ACCESS, 0, 0), ERROR_SUCCESS);
        ASSERT_EQ(::RegOverridePredefKey(HKEY_LOCAL_MACHINE, hive), ERROR_SUCCESS);
        ASSERT_EQ(reg::Key::Create(HKEY_LOCAL_MACHINE, FxPropertiesKeyPath(id), KEY_ALL_ACCESS, fx), S_OK);
    }
    void TearDown() override {
        fx = {};
        ::RegOverridePredefKey(HKEY_LOCAL_MACHINE, nullptr);
        if (hive != nullptr) {
            ::RegCloseKey(hive);
        }
    }

    HRESULT Install(Strategy strategy = Strategy::Auto) {
        const FxSnapshot before = ReadFxSnapshot(id);
        return ApplyInstallPlan(id, before, PlanInstall(before, strategy), strategy, report);
    }
    HRESULT Uninstall() { return RestoreEndpoint(id, report); }

    // Every value of the key, whether we know it or not.
    std::map<std::wstring, reg::RawValue> Values() {
        std::map<std::wstring, reg::RawValue> values;
        wchar_t name[256];
        for (DWORD i = 0;; ++i) {
            DWORD length = 256;
            if (::RegEnumValueW(fx.get(), i, name, &length, nullptr, nullptr, nullptr, nullptr) != ERROR_SUCCESS) {
                return values;
            }
            values[name] = *fx.ReadRaw(name);
        }
    }

    const EndpointId id = *ParseEndpointId(L"{0.0.1.00000000}.{a1b2c3d4-1111-2222-3333-444455556666}");
    const std::wstring pack = L"SWD\\DRIVERENUM\\{0}#VocaEffectPack&1&38cf50d&0";
    test::TempFolder folder;
    HKEY hive = nullptr;
    reg::Key fx;
    Report report;
};

TEST_F(EndpointRegistryTest, VoiceClarityAndDisabledEnhancementsComeBackExactly) {
    ASSERT_EQ(fx.WriteString(fx::kEffectPack, pack), S_OK);
    ASSERT_EQ(fx.WriteDword(fx::kDisableSysFx, 1), S_OK);
    ASSERT_EQ(fx.WriteString(L"{somebody-else},1", L"untouched"), S_OK);
    const auto before = Values();

    ASSERT_EQ(Install(), S_OK);
    const FxSnapshot installed = ReadFxSnapshot(id);
    EXPECT_EQ(QueryInstallState(installed), InstallState::InstalledEndpointEffect);
    EXPECT_FALSE(installed.EffectsDisabled());
    EXPECT_EQ(EffectPackName(installed), L"");
    EXPECT_TRUE(HasBackup(id));
    ASSERT_EQ(EndpointsWithBackup().size(), 1u);

    ASSERT_EQ(Uninstall(), S_OK);
    EXPECT_EQ(Values(), before);
    EXPECT_FALSE(HasBackup(id));
    EXPECT_TRUE(report.empty()) << text::ToUtf8(report.front());
}

TEST_F(EndpointRegistryTest, RepairingDoesNotForgetTheFirstState) {
    ASSERT_EQ(fx.WriteDword(fx::kDisableSysFx, 1), S_OK);
    const auto before = Values();
    ASSERT_EQ(Install(), S_OK);
    // Windows selects an effect pack; the user repairs, twice.
    ASSERT_EQ(fx.WriteString(fx::kEffectPack, pack), S_OK);
    ASSERT_EQ(Install(), S_OK);
    ASSERT_EQ(Install(), S_OK);
    EXPECT_EQ(EffectPackName(ReadFxSnapshot(id)), L"");
    ASSERT_EQ(Uninstall(), S_OK);
    auto expected = before;
    expected[fx::kEffectPack] = reg::MakeString(pack);  // not there before Somike, but not ours either
    EXPECT_EQ(Values(), expected);
}

TEST_F(EndpointRegistryTest, ADriverUpdateInBetweenDoesNotLoseTheEnhancementSwitch) {
    ASSERT_EQ(fx.WriteDword(fx::kDisableSysFx, 1), S_OK);
    ASSERT_EQ(Install(), S_OK);
    ASSERT_EQ(fx.DeleteValue(fx::kEndpointEffect), S_OK);  // the driver removed Somike
    ASSERT_EQ(Install(), S_OK);
    ASSERT_EQ(Uninstall(), S_OK);
    EXPECT_EQ(fx.ReadDword(fx::kDisableSysFx), 1u);
}

TEST_F(EndpointRegistryTest, ValuesChangedAfterInstallationAreLeftAlone) {
    ASSERT_EQ(Install(), S_OK);
    const std::wstring oem = L"{11111111-2222-3333-4444-555555555555}";
    ASSERT_EQ(fx.WriteString(fx::kEndpointEffect, oem), S_OK);
    ASSERT_EQ(Uninstall(), S_OK);
    EXPECT_EQ(fx.ReadString(fx::kEndpointEffect), oem);
    EXPECT_EQ(report.size(), 1u);
}

TEST_F(EndpointRegistryTest, AMicrophoneThatIsGoneIsNotRecreated) {
    ASSERT_EQ(fx.WriteString(fx::kEffectPack, pack), S_OK);
    ASSERT_EQ(Install(), S_OK);
    fx = {};
    ASSERT_EQ(reg::DeleteTree(HKEY_LOCAL_MACHINE, EndpointKeyPath(id)), S_OK);
    EXPECT_EQ(Uninstall(), S_OK);
    EXPECT_FALSE(HasBackup(id));
    reg::Key gone;
    EXPECT_NE(reg::Key::Open(HKEY_LOCAL_MACHINE, FxPropertiesKeyPath(id), KEY_READ, gone), S_OK);
}

TEST_F(EndpointRegistryTest, SurvivesAnInterruptedBackup) {
    ASSERT_EQ(fx.WriteDword(fx::kDisableSysFx, 1), S_OK);
    const auto before = Values();
    ASSERT_EQ(Install(), S_OK);
    // Power loss after the old backup was removed, before the new one took its place.
    ASSERT_EQ(reg::RenameKey(HKEY_LOCAL_MACHINE, BackupKeyPath(id), id.guid + L".new"), S_OK);
    EXPECT_TRUE(HasBackup(id));
    EXPECT_EQ(EndpointsWithBackup().size(), 1u);
    ASSERT_EQ(Uninstall(), S_OK);
    EXPECT_EQ(Values(), before);
    EXPECT_FALSE(HasBackup(id));
}

TEST_F(EndpointRegistryTest, WorksWithTheDriverEffectKept) {
    const std::wstring oem = L"{11111111-2222-3333-4444-555555555555}";
    ASSERT_EQ(fx.WriteString(fx::kEndpointEffect, oem), S_OK);
    const auto before = Values();
    EXPECT_EQ(Install(), E_ABORT);
    EXPECT_EQ(Values(), before);
    ASSERT_EQ(Install(Strategy::Composite), S_OK);
    EXPECT_EQ(QueryInstallState(ReadFxSnapshot(id)), InstallState::InstalledCompositeEndpoint);
    ASSERT_EQ(Uninstall(), S_OK);
    EXPECT_EQ(Values(), before);
}

TEST_F(EndpointRegistryTest, ACheckpointUndoesInstallationExactly) {
    ASSERT_EQ(fx.WriteString(fx::kEffectPack, pack), S_OK);
    ASSERT_EQ(fx.WriteDword(fx::kDisableSysFx, 1), S_OK);
    const auto before = Values();
    const EndpointCheckpoint checkpoint = SaveCheckpoint(id);
    ASSERT_EQ(Install(), S_OK);
    ASSERT_EQ(RestoreCheckpoint(id, checkpoint, report), S_OK);
    EXPECT_EQ(Values(), before);
    EXPECT_FALSE(HasBackup(id));
}

TEST_F(EndpointRegistryTest, ACheckpointUndoesRemovalWithItsBackup) {
    ASSERT_EQ(fx.WriteDword(fx::kDisableSysFx, 1), S_OK);
    const auto original = Values();
    ASSERT_EQ(Install(), S_OK);
    const auto installed = Values();
    const EndpointCheckpoint checkpoint = SaveCheckpoint(id);
    ASSERT_EQ(Uninstall(), S_OK);
    ASSERT_EQ(RestoreCheckpoint(id, checkpoint, report), S_OK);
    EXPECT_EQ(Values(), installed);
    ASSERT_EQ(Uninstall(), S_OK) << "and it can still be removed";
    EXPECT_EQ(Values(), original);
}

}  // namespace
}  // namespace somike::installer
