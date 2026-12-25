#include <windows.h>

#include <algorithm>
#include <cwchar>
#include <iterator>
#include <optional>
#include <string>
#include <vector>

#include "somike/common/hresult.h"
#include "somike/common/registry.h"
#include "somike/installer/endpoint_backup.h"
#include "somike/installer/system_install.h"

namespace somike::installer {

namespace {

constexpr REGSAM kRead = KEY_READ | KEY_WOW64_64KEY;
constexpr REGSAM kWrite = KEY_WRITE | KEY_WOW64_64KEY;
// The backup is written under this name first and takes the place of the old
// one in a single step, so there is a complete backup at any time.
constexpr wchar_t kPendingSuffix[] = L".new";
constexpr wchar_t kComplete[] = L"Complete";

std::wstring PendingKeyPath(const EndpointId& id) { return BackupKeyPath(id) + kPendingSuffix; }

std::wstring UtcTimestamp() {
    SYSTEMTIME now{};
    ::GetSystemTime(&now);
    wchar_t buffer[32];
    std::swprintf(buffer, std::size(buffer), L"%04u-%02u-%02uT%02u:%02u:%02uZ", now.wYear,
                  now.wMonth, now.wDay, now.wHour, now.wMinute, now.wSecond);
    return buffer;
}

HRESULT WriteBackup(const std::wstring& path, const EndpointId& id, Strategy strategy,
                    const std::vector<BackupEntry>& entries) {
    reg::Key key;
    HRESULT hr = reg::Key::Create(HKEY_LOCAL_MACHINE, path, kWrite, key);
    if (SUCCEEDED(hr)) hr = key.WriteString(L"EndpointId", id.full);
    if (SUCCEEDED(hr)) hr = key.WriteString(L"Strategy", ToString(strategy));
    if (SUCCEEDED(hr)) hr = key.WriteString(L"InstalledAtUtc", UtcTimestamp());

    for (std::size_t i = 0; SUCCEEDED(hr) && i < entries.size(); ++i) {
        const BackupEntry& entry = entries[i];
        reg::Key item;
        hr = reg::Key::Create(HKEY_LOCAL_MACHINE, path + L"\\" + std::to_wstring(i), kWrite, item);
        if (SUCCEEDED(hr)) hr = item.WriteString(L"Kind", L"fx");
        if (SUCCEEDED(hr)) hr = item.WriteString(L"Name", entry.name);
        if (SUCCEEDED(hr)) hr = item.WriteDword(L"HasOriginal", entry.original ? 1 : 0);
        if (SUCCEEDED(hr) && entry.original) hr = item.WriteRaw(L"Original", *entry.original);
        if (SUCCEEDED(hr)) hr = item.WriteDword(L"HasWritten", entry.written ? 1 : 0);
        if (SUCCEEDED(hr) && entry.written) hr = item.WriteRaw(L"Written", *entry.written);
    }
    if (SUCCEEDED(hr)) hr = key.WriteDword(kComplete, 1);
    return hr;
}

HRESULT SaveBackup(const EndpointId& id, Strategy strategy, const std::vector<BackupEntry>& entries) {
    const std::wstring pending = PendingKeyPath(id);
    HRESULT hr = reg::DeleteTree(HKEY_LOCAL_MACHINE, pending);
    if (SUCCEEDED(hr)) hr = WriteBackup(pending, id, strategy, entries);
    if (SUCCEEDED(hr)) hr = reg::DeleteTree(HKEY_LOCAL_MACHINE, BackupKeyPath(id));
    if (SUCCEEDED(hr)) hr = reg::RenameKey(HKEY_LOCAL_MACHINE, pending, id.guid);
    return hr;
}

std::optional<std::vector<BackupEntry>> ReadBackup(const std::wstring& path) {
    reg::Key key;
    if (FAILED(reg::Key::Open(HKEY_LOCAL_MACHINE, path, kRead, key))) {
        return std::nullopt;
    }
    std::vector<BackupEntry> entries;
    for (const std::wstring& sub : key.SubKeyNames()) {
        reg::Key item;
        if (FAILED(reg::Key::Open(HKEY_LOCAL_MACHINE, path + L"\\" + sub, kRead, item))) {
            continue;
        }
        BackupEntry entry;
        entry.name = item.ReadString(L"Name").value_or(L"");
        const bool has_original = item.ReadDword(L"HasOriginal").value_or(0) != 0;
        const bool has_written = item.ReadDword(L"HasWritten").value_or(0) != 0;
        if (has_original) entry.original = item.ReadRaw(L"Original");
        if (has_written) entry.written = item.ReadRaw(L"Written");
        // Never act on a damaged entry: a lost original would delete the value.
        if (entry.name.empty() || item.ReadString(L"Kind") != L"fx" ||
            has_original != entry.original.has_value() || has_written != entry.written.has_value()) {
            continue;
        }
        entries.push_back(std::move(entry));
    }
    return entries;
}

bool IsComplete(const std::wstring& path) {
    reg::Key key;
    return SUCCEEDED(reg::Key::Open(HKEY_LOCAL_MACHINE, path, kRead, key)) &&
           key.ReadDword(kComplete).value_or(0) == 1;
}

std::optional<std::vector<BackupEntry>> LoadBackup(const EndpointId& id) {
    if (auto entries = ReadBackup(BackupKeyPath(id))) {
        return entries;
    }
    // Interrupted between removing the old backup and renaming the new one.
    return IsComplete(PendingKeyPath(id)) ? ReadBackup(PendingKeyPath(id)) : std::nullopt;
}

HRESULT DeleteBackup(const EndpointId& id) {
    const HRESULT pending = reg::DeleteTree(HKEY_LOCAL_MACHINE, PendingKeyPath(id));
    const HRESULT main = reg::DeleteTree(HKEY_LOCAL_MACHINE, BackupKeyPath(id));
    return FAILED(main) ? main : pending;
}

HRESULT WriteValue(const reg::Key& key, const std::wstring& name, const std::optional<reg::RawValue>& value) {
    return value ? key.WriteRaw(name, *value) : key.DeleteValue(name);
}

HRESULT ApplyEdits(const EndpointId& id, const std::vector<RegistryEdit>& edits) {
    if (edits.empty()) {
        return S_OK;
    }
    reg::Key fx;
    HRESULT hr = reg::Key::CreateForRestore(HKEY_LOCAL_MACHINE, FxPropertiesKeyPath(id), fx);
    for (std::size_t i = 0; SUCCEEDED(hr) && i < edits.size(); ++i) {
        hr = WriteValue(fx, edits[i].name, ExpectedValue(edits[i]));
    }
    return hr;
}

}  // namespace

HRESULT ApplyInstallPlan(const EndpointId& id, const FxSnapshot& before, const InstallPlan& plan,
                         Strategy strategy, Report& report) {
    if (plan.status == PlanStatus::Refused) {
        return E_ABORT;
    }
    std::vector<BackupEntry> entries = BackupEntriesFor(before, plan);
    if (entries.empty()) {
        return S_OK;
    }
    if (auto existing = LoadBackup(id)) {
        entries = MergeBackup(std::move(*existing), std::move(entries), plan.status);
    }

    // Backup first: whatever fails below, removing Somike restores the
    // original state.
    if (const HRESULT hr = SaveBackup(id, strategy, entries); FAILED(hr)) {
        report.push_back(L"Could not write the backup; nothing was changed: " +
                         win32::FormatHResult(hr));
        return hr;
    }

    std::vector<RegistryEdit> edits = plan.fx_edits;
    if (plan.enable_effects) {
        edits.push_back(RegistryEdit::SetDword(fx::kDisableSysFx, 0));
    }
    const HRESULT hr = ApplyEdits(id, edits);
    if (FAILED(hr)) {
        report.push_back(L"Changing the microphone's effects failed: " + win32::FormatHResult(hr));
    }
    return hr;
}

HRESULT RestoreEndpoint(const EndpointId& id, Report& report) {
    reg::Key reader;
    const HRESULT opened = reg::Key::Open(HKEY_LOCAL_MACHINE, FxPropertiesKeyPath(id), kRead, reader);
    if (opened == HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND)) {
        // Unplugged for good, or the driver was reinstalled: do not bring back
        // settings of a device that no longer has any.
        return DeleteBackup(id);
    }
    if (FAILED(opened)) {
        report.push_back(L"Could not read the microphone's effects: " + win32::FormatHResult(opened));
        return opened;
    }

    // Every value on its own: one failure does not keep the others from being
    // restored, and the backup stays for the next attempt.
    HRESULT result = S_OK;
    for (const BackupEntry& entry : LoadBackup(id).value_or(std::vector<BackupEntry>{})) {
        switch (DecideRestore(entry, reader.ReadRaw(entry.name))) {
            case RestoreAction::Nothing:
                break;
            case RestoreAction::KeepForeign:
                report.push_back(L"Left " + entry.name +
                                 L" as it is: it was changed after Somike was installed.");
                break;
            case RestoreAction::Restore: {
                reg::Key writer;
                HRESULT hr =
                    reg::Key::CreateForRestore(HKEY_LOCAL_MACHINE, FxPropertiesKeyPath(id), writer);
                if (SUCCEEDED(hr)) hr = WriteValue(writer, entry.name, entry.original);
                if (FAILED(hr)) {
                    report.push_back(L"Could not restore " + entry.name + L": " +
                                     win32::FormatHResult(hr));
                    result = hr;
                }
                break;
            }
        }
    }

    // Whatever the backup said, make sure no Somike CLSID is left behind.
    if (const HRESULT hr = ApplyEdits(id, PlanRemoval(ReadFxSnapshot(id))); FAILED(hr)) {
        report.push_back(L"Could not remove Somike from the microphone: " + win32::FormatHResult(hr));
        return hr;
    }
    return SUCCEEDED(result) ? DeleteBackup(id) : result;
}

EndpointCheckpoint SaveCheckpoint(const EndpointId& id) {
    EndpointCheckpoint checkpoint{ReadFxSnapshot(id), LoadBackup(id), Strategy::Auto};
    reg::Key key;
    if (SUCCEEDED(reg::Key::Open(HKEY_LOCAL_MACHINE, BackupKeyPath(id), kRead, key))) {
        checkpoint.strategy =
            ParseStrategy(key.ReadString(L"Strategy").value_or(L"")).value_or(Strategy::Auto);
    }
    return checkpoint;
}

HRESULT RestoreCheckpoint(const EndpointId& id, const EndpointCheckpoint& checkpoint, Report& report) {
    reg::Key reader;
    const HRESULT opened = reg::Key::Open(HKEY_LOCAL_MACHINE, FxPropertiesKeyPath(id), kRead, reader);
    if (opened == HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND)) {
        return S_OK;  // unplugged meanwhile, or nothing was written yet
    }
    HRESULT result = opened;
    const auto restore = [&](const wchar_t* name, const std::optional<reg::RawValue>& value) {
        if (FAILED(opened) || reader.ReadRaw(name) == value) {
            return;
        }
        reg::Key writer;
        HRESULT hr = reg::Key::CreateForRestore(HKEY_LOCAL_MACHINE, FxPropertiesKeyPath(id), writer);
        if (SUCCEEDED(hr)) hr = WriteValue(writer, name, value);
        if (FAILED(hr)) {
            report.push_back(std::wstring(L"Could not put back ") + name + L": " + win32::FormatHResult(hr));
            result = hr;
        }
    };
    for (const wchar_t* name : fx::kTrackedValues) {
        restore(name, checkpoint.effects.Raw(name));
    }
    restore(fx::kDisableSysFx, checkpoint.effects.disable_sysfx);
    if (FAILED(result)) {
        return result;  // keep the newer backup: it knows what is still changed
    }
    return checkpoint.backup ? SaveBackup(id, checkpoint.strategy, *checkpoint.backup) : DeleteBackup(id);
}

bool HasBackup(const EndpointId& id) { return LoadBackup(id).has_value(); }

std::vector<EndpointId> EndpointsWithBackup() {
    std::vector<EndpointId> result;
    reg::Key root;
    if (FAILED(reg::Key::Open(HKEY_LOCAL_MACHINE, kBackupRootKeyPath, kRead, root))) {
        return result;
    }
    for (const std::wstring& sub : root.SubKeyNames()) {
        reg::Key key;
        if (FAILED(reg::Key::Open(HKEY_LOCAL_MACHINE, std::wstring(kBackupRootKeyPath) + L"\\" + sub,
                                  kRead, key))) {
            continue;
        }
        const auto id = ParseEndpointId(key.ReadString(L"EndpointId").value_or(L""));
        const auto known = [&](const EndpointId& e) { return e.guid == id->guid; };
        if (id && std::none_of(result.begin(), result.end(), known)) {
            result.push_back(*id);
        }
    }
    return result;
}

}  // namespace somike::installer
