// Who may use the shared ring file, and safe handling of files in a place
// where any user could have prepared something (%ProgramData%).
//
// The ring carries audio into the microphone and, while live, the routed app
// audio. Read or write access to it therefore means "may speak as the user"
// and "may listen to the app". It is granted to:
//   * the Windows accounts that ran Somike's setup, each by its own SID;
//   * the audio engine: LOCAL SERVICE, the account of audiodg.exe, and the
//     service SID NT SERVICE\AudioSrv;
//   * SYSTEM and Administrators.
// Not to INTERACTIVE or Users: with fast user switching that would let every
// account on the PC in. Programs that run as the same user are inside the same
// security boundary; no file permission can tell them apart.
#pragma once

#include <windows.h>

#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace somike::installer {

// The SID of a person's account (local, domain or Microsoft Entra), not of a
// group or a well-known identity such as Everyone. Checks the form only.
[[nodiscard]] bool IsAccountSid(std::wstring_view sid);

// Pure. `users` are account SIDs, `audio_service` is the SID of
// NT SERVICE\AudioSrv if it could be resolved.
[[nodiscard]] std::wstring RingFileSddl(const std::vector<std::wstring>& users,
                                        const std::optional<std::wstring>& audio_service);

// Account SIDs that the file's DACL grants access to.
[[nodiscard]] std::vector<std::wstring> GrantedAccounts(HANDLE file);
// The file is open to every logged-on user, as Somike 1.x created it.
// False if it does not exist or cannot be read.
[[nodiscard]] bool GrantsInteractiveUsers(const std::wstring& path);

// A regular file or folder: no link of any kind, and no second name.
[[nodiscard]] bool IsPlainFile(HANDLE file);

}  // namespace somike::installer
