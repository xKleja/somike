#include <windows.h>
#include <aclapi.h>
#include <sddl.h>

#include <algorithm>
#include <iterator>
#include <optional>
#include <string>
#include <vector>

#include "somike/common/hresult.h"
#include "somike/common/mapped_file.h"
#include "somike/common/registry.h"
#include "somike/common/ring_path.h"
#include "somike/common/unique_handle.h"
#include "somike/dsp/ring_writer.h"
#include "somike/installer/ring_access.h"
#include "somike/installer/system_install.h"
#include "somike/protocol/shared_ring.h"

namespace somike::installer {

namespace proto = somike::protocol;

namespace {

// Only SYSTEM and Administrators may put anything into the folder.
constexpr wchar_t kDirectorySddl[] = L"O:BAG:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)";
constexpr DWORD kShareAll = FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE;

// Owns a self-relative security descriptor built from SDDL.
class SecurityDescriptor {
public:
    explicit SecurityDescriptor(const std::wstring& sddl) {
        ::ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl.c_str(), SDDL_REVISION_1,
                                                               &descriptor_, nullptr);
    }
    ~SecurityDescriptor() { ::LocalFree(descriptor_); }
    SecurityDescriptor(const SecurityDescriptor&) = delete;
    SecurityDescriptor& operator=(const SecurityDescriptor&) = delete;

    [[nodiscard]] bool valid() const noexcept { return descriptor_ != nullptr; }
    [[nodiscard]] SECURITY_ATTRIBUTES attributes() const noexcept {
        return {sizeof(SECURITY_ATTRIBUTES), descriptor_, FALSE};
    }

    // Through a handle, so the object cannot be swapped for another meanwhile.
    [[nodiscard]] HRESULT ApplyTo(HANDLE object) const noexcept {
        BOOL present = FALSE;
        BOOL defaulted = FALSE;
        PACL dacl = nullptr;
        PSID owner = nullptr;
        if (!::GetSecurityDescriptorDacl(descriptor_, &present, &dacl, &defaulted) || dacl == nullptr ||
            !::GetSecurityDescriptorOwner(descriptor_, &owner, &defaulted)) {
            return E_UNEXPECTED;
        }
        const DWORD status = ::SetSecurityInfo(object, SE_FILE_OBJECT,
                                               OWNER_SECURITY_INFORMATION | DACL_SECURITY_INFORMATION |
                                                   PROTECTED_DACL_SECURITY_INFORMATION,
                                               owner, nullptr, dacl, nullptr);
        return HRESULT_FROM_WIN32(status);
    }

private:
    PSECURITY_DESCRIPTOR descriptor_ = nullptr;
};

bool OwnedByAdministrators(HANDLE object) {
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    PSID owner = nullptr;
    if (::GetSecurityInfo(object, SE_FILE_OBJECT, OWNER_SECURITY_INFORMATION, &owner, nullptr, nullptr,
                          nullptr, &descriptor) != ERROR_SUCCESS) {
        return false;
    }
    const bool trusted = ::IsWellKnownSid(owner, WinBuiltinAdministratorsSid) ||
                         ::IsWellKnownSid(owner, WinLocalSystemSid);
    ::LocalFree(descriptor);
    return trusted;
}

// The service SID in the token of audiodg.exe.
std::optional<std::wstring> AudioServiceSid() {
    BYTE sid[SECURITY_MAX_SID_SIZE];
    DWORD sid_size = sizeof(sid);
    wchar_t domain[256];
    DWORD domain_size = static_cast<DWORD>(std::size(domain));
    SID_NAME_USE use{};
    LPWSTR text = nullptr;
    if (!::LookupAccountNameW(nullptr, L"NT SERVICE\\AudioSrv", sid, &sid_size, domain, &domain_size,
                              &use) ||
        !::ConvertSidToStringSidW(sid, &text)) {
        return std::nullopt;
    }
    std::wstring result(text);
    ::LocalFree(text);
    return result;
}

// Somebody who has logged on to this PC; groups have no profile.
bool HasProfile(const std::wstring& sid) {
    reg::Key key;
    return SUCCEEDED(reg::Key::Open(
        HKEY_LOCAL_MACHINE, L"SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\ProfileList\\" + sid,
        KEY_READ | KEY_WOW64_64KEY, key));
}

// Any user may create folders in %ProgramData%, so an existing one could be a
// trap: a link to somewhere else, or a folder its owner still controls.
HRESULT SecureDirectory(const std::wstring& path, Report& report) {
    const SecurityDescriptor security(kDirectorySddl);
    if (!security.valid()) {
        return win32::LastErrorAsHResult();
    }
    SECURITY_ATTRIBUTES attributes = security.attributes();
    if (::CreateDirectoryW(path.c_str(), &attributes)) {
        return S_OK;
    }
    if (::GetLastError() != ERROR_ALREADY_EXISTS) {
        return win32::LastErrorAsHResult();
    }
    const win32::UniqueFileHandle directory(::CreateFileW(
        path.c_str(), READ_CONTROL | WRITE_DAC | WRITE_OWNER | FILE_READ_ATTRIBUTES,
        FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING,
        FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, nullptr));
    if (!directory) {
        return win32::LastErrorAsHResult();
    }
    BY_HANDLE_FILE_INFORMATION info{};
    if (!::GetFileInformationByHandle(directory.get(), &info) ||
        (info.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) == 0 ||
        (info.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0) {
        report.push_back(path + L" is not a normal folder. Delete it and try again.");
        return HRESULT_FROM_WIN32(ERROR_DIRECTORY);
    }
    return security.ApplyTo(directory.get());
}

// Opens or creates a file of ours with exactly these permissions. A link, or a
// file that somebody else prepared, is removed first.
HRESULT OpenOwnFile(const std::wstring& path, const SecurityDescriptor& security,
                    win32::UniqueFileHandle& out) {
    SECURITY_ATTRIBUTES attributes = security.attributes();
    constexpr DWORD kAccess = GENERIC_READ | GENERIC_WRITE | WRITE_DAC | WRITE_OWNER;
    constexpr DWORD kFlags = FILE_ATTRIBUTE_NOT_CONTENT_INDEXED | FILE_FLAG_OPEN_REPARSE_POINT;
    out.reset(::CreateFileW(path.c_str(), kAccess, kShareAll, nullptr, OPEN_EXISTING, kFlags, nullptr));
    if (out && IsPlainFile(out.get()) && OwnedByAdministrators(out.get())) {
        return security.ApplyTo(out.get());
    }
    out.reset();
    if (!::DeleteFileW(path.c_str()) && ::GetLastError() != ERROR_FILE_NOT_FOUND) {
        return win32::LastErrorAsHResult();
    }
    out.reset(::CreateFileW(path.c_str(), kAccess, kShareAll, &attributes, CREATE_NEW, kFlags, nullptr));
    return out ? S_OK : win32::LastErrorAsHResult();
}

HRESULT Resize(HANDLE file, std::size_t bytes) {
    LARGE_INTEGER target{};
    target.QuadPart = static_cast<LONGLONG>(bytes);
    return ::SetFilePointerEx(file, target, nullptr, FILE_BEGIN) && ::SetEndOfFile(file)
               ? S_OK
               : win32::LastErrorAsHResult();
}

// The accounts that keep or get access: earlier ones that still exist, and `user`.
std::vector<std::wstring> RingUsers(const std::wstring& file, const std::wstring& user) {
    std::vector<std::wstring> users;
    const win32::UniqueFileHandle existing(::CreateFileW(file.c_str(), READ_CONTROL, kShareAll, nullptr,
                                                         OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT,
                                                         nullptr));
    if (existing && OwnedByAdministrators(existing.get())) {
        users = GrantedAccounts(existing.get());
    }
    if (std::find(users.begin(), users.end(), user) == users.end()) {
        users.push_back(user);
    }
    std::erase_if(users, [](const std::wstring& sid) { return !IsAccountSid(sid) || !HasProfile(sid); });
    return users;
}

}  // namespace

HRESULT CreateRingFile(const std::wstring& user_sid, Report& report) {
    const std::wstring file = paths::RingFile();
    if (const HRESULT hr = SecureDirectory(paths::DataDirectory(), report); FAILED(hr)) {
        return hr;
    }
    const std::vector<std::wstring> users = RingUsers(file, user_sid);
    if (users.empty()) {
        report.emplace_back(L"Could not find out which Windows account uses Somike.");
        return HRESULT_FROM_WIN32(ERROR_NO_SUCH_USER);
    }
    const std::optional<std::wstring> audio_service = AudioServiceSid();
    const SecurityDescriptor ring_security(RingFileSddl(users, audio_service));
    // The APO's log: nobody but the audio engine writes it, users may read it.
    const SecurityDescriptor log_security(RingFileSddl({}, audio_service) + L"(A;;FR;;;BU)");
    if (!ring_security.valid() || !log_security.valid()) {
        return win32::LastErrorAsHResult();
    }

    win32::UniqueFileHandle ring;
    if (const HRESULT hr = OpenOwnFile(file, ring_security, ring); FAILED(hr)) {
        report.push_back(L"Cannot prepare " + file + L": " + win32::FormatHResult(hr));
        return hr;
    }
    LARGE_INTEGER size{};
    if (!::GetFileSizeEx(ring.get(), &size)) {
        return win32::LastErrorAsHResult();
    }
    if (static_cast<unsigned long long>(size.QuadPart) != proto::kRegionBytes) {
        if (const HRESULT hr = Resize(ring.get(), proto::kRegionBytes); FAILED(hr)) {
            report.push_back(L"Cannot resize " + file + L" (is it in use?): " + win32::FormatHResult(hr));
            return hr;
        }
    }
    ring.reset();

    // Initialise the header (RingWriter does so when it is not yet valid).
    win32::MappedFile mapping;
    if (const HRESULT hr =
            mapping.Open(file, proto::kRegionBytes, win32::MappedFile::Access::ReadWrite);
        FAILED(hr)) {
        return hr;
    }
    if (!dsp::RingWriter(mapping.bytes()).valid()) {
        return E_UNEXPECTED;
    }
    report.push_back(L"Shared ring ready: " + file);

    // Truncated on every install. The APO cannot create it itself.
    win32::UniqueFileHandle log;
    HRESULT hr = OpenOwnFile(paths::ApoLogFile(), log_security, log);
    if (SUCCEEDED(hr)) hr = Resize(log.get(), 0);
    if (FAILED(hr)) {
        report.push_back(L"Warning: could not create " + paths::ApoLogFile() + L": " +
                         win32::FormatHResult(hr));
    }
    return S_OK;
}

HRESULT DeleteRingFile(Report& report) {
    const std::wstring file = paths::RingFile();
    ::DeleteFileW(paths::ApoLogFile().c_str());  // best effort
    if (::DeleteFileW(file.c_str()) || ::GetLastError() == ERROR_FILE_NOT_FOUND) {
        ::RemoveDirectoryW(paths::DataDirectory().c_str());  // only succeeds if empty
        return S_OK;
    }
    const HRESULT hr = win32::LastErrorAsHResult();
    report.push_back(L"Could not delete " + file + L" (still in use?): " +
                     win32::FormatHResult(hr));
    return hr;
}

}  // namespace somike::installer
