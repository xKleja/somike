#pragma once

#include <string>

namespace somike::core {

// SID of the account this process runs as, or empty.
[[nodiscard]] std::wstring CurrentUserSid();

// SID of the person logged on to this Windows session, or empty. Differs from
// CurrentUserSid() when somebody else's administrator account answered the
// Windows permission prompt.
[[nodiscard]] std::wstring SessionUserSid();

}  // namespace somike::core
