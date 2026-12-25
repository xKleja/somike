#include "somike/installer/endpoint_backup.h"

#include <algorithm>
#include <iterator>
#include <utility>

namespace somike::installer {

std::vector<BackupEntry> BackupEntriesFor(const FxSnapshot& before, const InstallPlan& plan) {
    std::vector<BackupEntry> entries;
    for (const RegistryEdit& edit : plan.fx_edits) {
        entries.push_back({edit.name, before.Raw(edit.name), ExpectedValue(edit)});
    }
    if (plan.enable_effects) {
        entries.push_back({fx::kDisableSysFx, before.disable_sysfx, reg::MakeDword(0)});
    }
    return entries;
}

std::vector<BackupEntry> MergeBackup(std::vector<BackupEntry> existing, std::vector<BackupEntry> changes,
                                     PlanStatus status) {
    const bool still_installed =
        status == PlanStatus::AlreadyInstalled || status == PlanStatus::Upgrade;
    for (BackupEntry& change : changes) {
        const auto earlier = std::find_if(existing.begin(), existing.end(),
                                          [&](const BackupEntry& e) { return e.name == change.name; });
        if (earlier == existing.end()) {
            continue;
        }
        if (still_installed || earlier->written == change.original) {
            change.original = std::move(earlier->original);
        }
        existing.erase(earlier);
    }
    std::move(existing.begin(), existing.end(), std::back_inserter(changes));
    return changes;
}

RestoreAction DecideRestore(const BackupEntry& entry, const std::optional<reg::RawValue>& current) {
    if (current == entry.original) {
        return RestoreAction::Nothing;
    }
    return current == entry.written ? RestoreAction::Restore : RestoreAction::KeepForeign;
}

}  // namespace somike::installer
