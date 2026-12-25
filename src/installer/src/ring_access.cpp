#include "somike/installer/ring_access.h"

#include <aclapi.h>
#include <sddl.h>

#include <algorithm>

#include "somike/common/unique_handle.h"

namespace somike::installer {

namespace {

// Calls visit(PSID) for every access-allowed entry of the object's DACL.
template <class Visitor>
void ForEachGrant(HANDLE file, Visitor visit) {
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    PACL dacl = nullptr;
    if (::GetSecurityInfo(file, SE_FILE_OBJECT, DACL_SECURITY_INFORMATION, nullptr, nullptr, &dacl,
                          nullptr, &descriptor) != ERROR_SUCCESS) {
        return;
    }
    for (WORD i = 0; dacl != nullptr && i < dacl->AceCount; ++i) {
        void* ace = nullptr;
        if (::GetAce(dacl, i, &ace) &&
            static_cast<const ACE_HEADER*>(ace)->AceType == ACCESS_ALLOWED_ACE_TYPE) {
            visit(static_cast<PSID>(&static_cast<ACCESS_ALLOWED_ACE*>(ace)->SidStart));
        }
    }
    ::LocalFree(descriptor);
}

}  // namespace

bool IsAccountSid(std::wstring_view sid) {
    // S-1-5-21-<domain: 3 numbers>-<account> or S-1-12-1-<4 numbers>.
    const bool windows = sid.starts_with(L"S-1-5-21-");
    if ((!windows && !sid.starts_with(L"S-1-12-1-")) || sid.size() > 80) {
        return false;
    }
    if (std::any_of(sid.begin() + 1, sid.end(),
                    [](wchar_t c) { return c != L'-' && (c < L'0' || c > L'9'); })) {
        return false;
    }
    PSID parsed = nullptr;
    if (!::ConvertStringSidToSidW(std::wstring(sid).c_str(), &parsed)) {
        return false;
    }
    const bool complete = *::GetSidSubAuthorityCount(parsed) == 5;
    ::LocalFree(parsed);
    return complete;
}

std::wstring RingFileSddl(const std::vector<std::wstring>& users,
                          const std::optional<std::wstring>& audio_service) {
    std::wstring sddl = L"O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFW;;;LS)";
    if (audio_service) {
        sddl += L"(A;;FRFW;;;" + *audio_service + L")";
    }
    for (const std::wstring& user : users) {
        sddl += L"(A;;FRFW;;;" + user + L")";
    }
    return sddl;
}

std::vector<std::wstring> GrantedAccounts(HANDLE file) {
    std::vector<std::wstring> accounts;
    ForEachGrant(file, [&](PSID sid) {
        LPWSTR text = nullptr;
        if (::ConvertSidToStringSidW(sid, &text)) {
            if (IsAccountSid(text) && std::find(accounts.begin(), accounts.end(), text) == accounts.end()) {
                accounts.emplace_back(text);
            }
            ::LocalFree(text);
        }
    });
    return accounts;
}

bool GrantsInteractiveUsers(const std::wstring& path) {
    const win32::UniqueFileHandle file(::CreateFileW(
        path.c_str(), READ_CONTROL, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr,
        OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr));
    bool found = false;
    if (file) {
        ForEachGrant(file.get(), [&](PSID sid) {
            found = found || ::IsWellKnownSid(sid, WinInteractiveSid) != FALSE;
        });
    }
    return found;
}

bool IsPlainFile(HANDLE file) {
    BY_HANDLE_FILE_INFORMATION info{};
    return ::GetFileInformationByHandle(file, &info) != FALSE &&
           (info.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) == 0 && info.nNumberOfLinks == 1;
}

}  // namespace somike::installer
