#pragma once

#include <windows.h>

#include <atomic>
#include <cstddef>
#include <cstdint>
#include <string>

#include "sound_catalog.h"

namespace somike::app {

struct HttpResponse {
    std::uint32_t status = 0;
    std::string body;
};

// Blocking HTTPS GET with WinHTTP: system proxy settings, certificate
// validation by Windows, TLS 1.2 or newer, no cookies, no automatic logon,
// gzip/deflate handled. `allowed` decides about the URL and every redirect;
// others fail with E_ACCESSDENIED. ERROR_FILE_TOO_LARGE when the body exceeds
// `max_bytes`, ERROR_CANCELLED once `cancelled` turns true.
// Any status code is a success at this level; check `status`.
[[nodiscard]] HRESULT HttpGet(const std::string& url, UrlFilter allowed, std::size_t max_bytes,
                              const std::atomic<bool>& cancelled, HttpResponse& out);

}  // namespace somike::app
