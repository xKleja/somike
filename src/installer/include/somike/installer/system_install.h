// Operations that change the system. All of them require an elevated
// (administrator) process; they are only called from somike-apoctl.exe.
#pragma once

#include <windows.h>

#include <optional>
#include <string>
#include <vector>

#include "somike/installer/endpoint_backup.h"
#include "somike/installer/endpoint_id.h"
#include "somike/installer/fx_config.h"
#include "somike/installer/install_plan.h"

namespace somike::installer {

// Human-readable progress/warning lines collected for the user.
using Report = std::vector<std::wstring>;

[[nodiscard]] bool IsProcessElevated() noexcept;

// Enables SeRestorePrivilege + SeBackupPrivilege (needed for MMDevices keys).
[[nodiscard]] HRESULT EnableInstallerPrivileges() noexcept;

// --- APO binary + COM registration ------------------------------------------
[[nodiscard]] std::wstring ApoInstallDirectory();  // %ProgramFiles%\Somike

// Copies the APO DLL to ApoInstallDirectory() (audiodg.exe cannot read user
// profile folders). Handles the case where the old DLL is currently loaded.
[[nodiscard]] HRESULT DeployApoDll(const std::wstring& source, std::wstring& installed_path,
                                   Report& report);
[[nodiscard]] HRESULT RegisterApo(const std::wstring& dll_path);
[[nodiscard]] HRESULT UnregisterApo();
[[nodiscard]] std::optional<std::wstring> RegisteredApoPath();

// --- Shared ring file --------------------------------------------------------
// Creates %ProgramData%\Somike\ring-v1.bin, or repairs its permissions, and
// initialises its header. The account `user_sid` gets access in addition to
// the accounts that already have it (see ring_access.h).
[[nodiscard]] HRESULT CreateRingFile(const std::wstring& user_sid, Report& report);
[[nodiscard]] HRESULT DeleteRingFile(Report& report);

// --- Endpoint configuration --------------------------------------------------
// These only write. Windows Audio has to be stopped meanwhile and the result
// has to be tried: see audio_change.h.

// Backs up every value the plan touches, then applies it. If it fails half-way,
// RestoreCheckpoint() has to follow.
[[nodiscard]] HRESULT ApplyInstallPlan(const EndpointId& id, const FxSnapshot& before,
                                       const InstallPlan& plan, Strategy strategy,
                                       Report& report);

// Restores backed-up values that are still exactly as we wrote them, then
// removes any remaining Somike CLSID from the endpoint.
[[nodiscard]] HRESULT RestoreEndpoint(const EndpointId& id, Report& report);

// An endpoint's effects and its backup as they are now, and the way back.
struct EndpointCheckpoint {
    FxSnapshot effects;
    std::optional<std::vector<BackupEntry>> backup;
    Strategy strategy = Strategy::Auto;
};
[[nodiscard]] EndpointCheckpoint SaveCheckpoint(const EndpointId& id);
[[nodiscard]] HRESULT RestoreCheckpoint(const EndpointId& id, const EndpointCheckpoint& checkpoint,
                                        Report& report);

[[nodiscard]] bool HasBackup(const EndpointId& id);
[[nodiscard]] std::vector<EndpointId> EndpointsWithBackup();

}  // namespace somike::installer
