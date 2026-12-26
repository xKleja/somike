// What we changed on an endpoint, and how to undo exactly that. Pure
// decisions; endpoint_install.cpp does the registry work.
#pragma once

#include <optional>
#include <string>
#include <vector>

#include "somike/common/registry.h"
#include "somike/installer/fx_config.h"
#include "somike/installer/install_plan.h"

namespace somike::installer {

// One changed value: what it was before, and exactly what we wrote. nullopt
// means that the value did not (or does not) exist.
struct BackupEntry {
    std::wstring name;
    std::optional<reg::RawValue> original;
    std::optional<reg::RawValue> written;
    bool operator==(const BackupEntry&) const = default;
};

// Everything the plan changes, with the values as they are now.
[[nodiscard]] std::vector<BackupEntry> BackupEntriesFor(const FxSnapshot& before,
                                                        const InstallPlan& plan);

// Combines the changes of this run with the backup of earlier ones, so that
// removing Somike leads back to the state from before the first installation:
//   * Somike is still installed: the first original always wins;
//   * Somike was gone (a driver update replaced the effects): an original
//     survives only if the value is still what we wrote. Otherwise the driver
//     or the user changed it, and that is the state to go back to.
[[nodiscard]] std::vector<BackupEntry> MergeBackup(std::vector<BackupEntry> existing,
                                                   std::vector<BackupEntry> changes, PlanStatus status);

enum class RestoreAction {
    Restore,     // the value is as we left it: put the original back
    Nothing,     // already the original (never changed, or restored before)
    KeepForeign  // changed after the installation by someone else: not ours to undo
};
[[nodiscard]] RestoreAction DecideRestore(const BackupEntry& entry,
                                          const std::optional<reg::RawValue>& current);

}  // namespace somike::installer
