#include "somike/core/user_account.h"

#include <windows.h>
#include <sddl.h>
#include <wtsapi32.h>

#include <iterator>
#include <vector>

#include "somike/common/unique_handle.h"

namespace somike::core {

namespace {

std::wstring SidText(PSID sid) {
    LPWSTR text = nullptr;
    if (!::ConvertSidToStringSidW(sid, &text)) {
        return {};
    }
    std::wstring result(text);
    ::LocalFree(text);
    return result;
}

std::wstring SessionValue(WTS_INFO_CLASS info) {
    LPWSTR text = nullptr;
    DWORD bytes = 0;
    if (!::WTSQuerySessionInformationW(WTS_CURRENT_SERVER_HANDLE, WTS_CURRENT_SESSION, info, &text, &bytes)) {
        return {};
    }
    std::wstring result(text);
    ::WTSFreeMemory(text);
    return result;
}

}  // namespace

std::wstring CurrentUserSid() {
    HANDLE raw = nullptr;
    if (!::OpenProcessToken(::GetCurrentProcess(), TOKEN_QUERY, &raw)) {
        return {};
    }
    const win32::UniqueHandle token(raw);
    DWORD size = 0;
    ::GetTokenInformation(token.get(), TokenUser, nullptr, 0, &size);
    std::vector<BYTE> buffer(size);
    if (size == 0 || !::GetTokenInformation(token.get(), TokenUser, buffer.data(), size, &size)) {
        return {};
    }
    return SidText(reinterpret_cast<const TOKEN_USER*>(buffer.data())->User.Sid);
}

std::wstring SessionUserSid() {
    const std::wstring name = SessionValue(WTSUserName);
    if (name.empty()) {
        return {};
    }
    const std::wstring account = SessionValue(WTSDomainName) + L"\\" + name;
    BYTE sid[SECURITY_MAX_SID_SIZE];
    DWORD sid_size = sizeof(sid);
    wchar_t domain[256];
    DWORD domain_size = static_cast<DWORD>(std::size(domain));
    SID_NAME_USE use{};
    if (!::LookupAccountNameW(nullptr, account.c_str(), sid, &sid_size, domain, &domain_size, &use) ||
        use != SidTypeUser) {
        return {};
    }
    return SidText(sid);
}

}  // namespace somike::core
