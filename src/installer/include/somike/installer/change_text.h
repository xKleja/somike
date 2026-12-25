// What the user reads after setup, removal or an update of the audio effect.
// Pure, so every outcome is covered by a test.
#pragma once

#include <string>
#include <vector>

#include "somike/installer/audio_change.h"

namespace somike::installer {

struct ChangeTexts {
    std::wstring done;
    std::wstring goal;  // completes "..., so {goal}": what did not happen
};
[[nodiscard]] ChangeTexts InstallTexts();
[[nodiscard]] ChangeTexts UninstallTexts();
[[nodiscard]] ChangeTexts ReloadTexts();

// `reason`: why Windows Audio could not be stopped. `lost`: services that ran
// before and did not start again.
[[nodiscard]] std::wstring Explain(ChangeResult result, const ChangeTexts& texts, const std::wstring& reason,
                                   const std::vector<std::wstring>& lost);

}  // namespace somike::installer
