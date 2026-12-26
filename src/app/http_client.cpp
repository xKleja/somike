#include "http_client.h"

#include <winhttp.h>

#include <memory>

#include "somike/common/hresult.h"
#include "somike/common/strings.h"
#include "somike/version.h"

namespace somike::app {

namespace {

struct InternetCloser {
    void operator()(HINTERNET handle) const noexcept { ::WinHttpCloseHandle(handle); }
};
using InternetHandle = std::unique_ptr<void, InternetCloser>;

constexpr wchar_t kUserAgent[] = L"Somike/" SOMIKE_VERSION_WSTRING;
constexpr int kConnectTimeoutMs = 8000;
constexpr int kTransferTimeoutMs = 10000;   // per send or receive
constexpr ULONGLONG kTotalTimeoutMs = 60000;  // a server that drips bytes does not hold us forever
constexpr int kMaxRedirects = 5;

HRESULT LastError() { return win32::LastErrorAsHResult(); }

template <class T>
bool SetOption(const InternetHandle& handle, DWORD option, T value) {
    return ::WinHttpSetOption(handle.get(), option, &value, sizeof(value)) != FALSE;
}

std::wstring Header(HINTERNET request, DWORD query) {
    DWORD bytes = 0;
    ::WinHttpQueryHeaders(request, query, WINHTTP_HEADER_NAME_BY_INDEX, WINHTTP_NO_OUTPUT_BUFFER, &bytes,
                          WINHTTP_NO_HEADER_INDEX);
    if (::GetLastError() != ERROR_INSUFFICIENT_BUFFER || bytes > 16 * 1024) {
        return {};
    }
    std::wstring value(bytes / sizeof(wchar_t), L'\0');
    if (!::WinHttpQueryHeaders(request, query, WINHTTP_HEADER_NAME_BY_INDEX, value.data(), &bytes,
                               WINHTTP_NO_HEADER_INDEX)) {
        return {};
    }
    value.resize(bytes / sizeof(wchar_t));
    return value;
}

HRESULT ReadBody(HINTERNET request, std::size_t max_bytes, ULONGLONG deadline, const std::atomic<bool>& cancelled,
                 std::string& body) {
    for (;;) {
        if (cancelled) {
            return HRESULT_FROM_WIN32(ERROR_CANCELLED);
        }
        if (::GetTickCount64() > deadline) {
            return HRESULT_FROM_WIN32(ERROR_TIMEOUT);
        }
        DWORD available = 0;
        if (!::WinHttpQueryDataAvailable(request, &available)) {
            return LastError();
        }
        if (available == 0) {
            return S_OK;
        }
        if (body.size() + available > max_bytes) {
            return HRESULT_FROM_WIN32(ERROR_FILE_TOO_LARGE);
        }
        const std::size_t offset = body.size();
        body.resize(offset + available);
        DWORD read = 0;
        if (!::WinHttpReadData(request, body.data() + offset, available, &read)) {
            return LastError();
        }
        body.resize(offset + read);
    }
}

// One request, no redirects followed; `location` is set for a redirect.
HRESULT GetOnce(HINTERNET session, const std::string& url, std::size_t max_bytes, ULONGLONG deadline,
                const std::atomic<bool>& cancelled, HttpResponse& out, std::string& location) {
    const std::wstring wide = text::FromUtf8(url);
    URL_COMPONENTS parts{};
    parts.dwStructSize = sizeof(parts);
    parts.dwHostNameLength = static_cast<DWORD>(-1);
    parts.dwUrlPathLength = static_cast<DWORD>(-1);
    parts.dwExtraInfoLength = static_cast<DWORD>(-1);
    if (!::WinHttpCrackUrl(wide.c_str(), static_cast<DWORD>(wide.size()), 0, &parts)) {
        return LastError();
    }
    if (parts.nScheme != INTERNET_SCHEME_HTTPS || parts.dwHostNameLength == 0) {
        return E_INVALIDARG;
    }
    const std::wstring host(parts.lpszHostName, parts.dwHostNameLength);
    std::wstring path(parts.lpszUrlPath, parts.dwUrlPathLength);
    if (parts.dwExtraInfoLength != 0) {
        path.append(parts.lpszExtraInfo, parts.dwExtraInfoLength);
    }
    if (const auto fragment = path.find(L'#'); fragment != std::wstring::npos) {
        path.resize(fragment);
    }
    if (path.empty()) {
        path = L"/";
    }

    const InternetHandle connection(::WinHttpConnect(session, host.c_str(), INTERNET_DEFAULT_HTTPS_PORT, 0));
    if (!connection) {
        return LastError();
    }
    const InternetHandle request(::WinHttpOpenRequest(connection.get(), L"GET", path.c_str(), nullptr,
                                                      WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES,
                                                      WINHTTP_FLAG_SECURE));
    if (!request) {
        return LastError();
    }
    // Redirects are checked against the allow list by the caller. Never send
    // the user's Windows credentials to a server that asks for them.
    if (!SetOption<DWORD>(request, WINHTTP_OPTION_REDIRECT_POLICY, WINHTTP_OPTION_REDIRECT_POLICY_NEVER) ||
        !SetOption<DWORD>(request, WINHTTP_OPTION_DISABLE_FEATURE, WINHTTP_DISABLE_COOKIES) ||
        !SetOption<DWORD>(request, WINHTTP_OPTION_AUTOLOGON_POLICY, WINHTTP_AUTOLOGON_SECURITY_LEVEL_HIGH)) {
        return LastError();
    }
    SetOption<DWORD>(request, WINHTTP_OPTION_DECOMPRESSION, WINHTTP_DECOMPRESSION_FLAG_ALL);

    if (!::WinHttpSendRequest(request.get(), WINHTTP_NO_ADDITIONAL_HEADERS, 0, WINHTTP_NO_REQUEST_DATA, 0, 0, 0) ||
        !::WinHttpReceiveResponse(request.get(), nullptr)) {
        return LastError();
    }
    DWORD status = 0;
    DWORD size = sizeof(status);
    if (!::WinHttpQueryHeaders(request.get(), WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
                               WINHTTP_HEADER_NAME_BY_INDEX, &status, &size, WINHTTP_NO_HEADER_INDEX)) {
        return LastError();
    }
    out.status = status;
    if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308) {
        location = text::ToUtf8(Header(request.get(), WINHTTP_QUERY_LOCATION));
        return S_OK;
    }
    return ReadBody(request.get(), max_bytes, deadline, cancelled, out.body);
}

}  // namespace

HRESULT HttpGet(const std::string& url, UrlFilter allowed, std::size_t max_bytes,
                const std::atomic<bool>& cancelled, HttpResponse& out) {
    out = {};
    if (cancelled) {
        return HRESULT_FROM_WIN32(ERROR_CANCELLED);
    }
    const InternetHandle session(::WinHttpOpen(kUserAgent, WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY,
                                               WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0));
    if (!session) {
        return LastError();
    }
    ::WinHttpSetTimeouts(session.get(), kConnectTimeoutMs, kConnectTimeoutMs, kTransferTimeoutMs,
                         kTransferTimeoutMs);
    SetOption<DWORD>(session, WINHTTP_OPTION_SECURE_PROTOCOLS,
                     WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_2 | WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_3);

    const ULONGLONG deadline = ::GetTickCount64() + kTotalTimeoutMs;
    std::string next = url;
    for (int hop = 0; hop <= kMaxRedirects; ++hop) {
        if (!allowed(next)) {
            return E_ACCESSDENIED;
        }
        std::string location;
        const HRESULT hr = GetOnce(session.get(), next, max_bytes, deadline, cancelled, out, location);
        if (FAILED(hr) || location.empty()) {
            if (FAILED(hr)) {
                out.body.clear();
            }
            return hr;
        }
        const auto target = ResolveRedirect(next, location, allowed);
        if (!target) {
            return E_ACCESSDENIED;
        }
        next = *target;
    }
    return HRESULT_FROM_WIN32(ERROR_WINHTTP_REDIRECT_FAILED);
}

}  // namespace somike::app
