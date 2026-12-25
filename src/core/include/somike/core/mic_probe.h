#pragma once

#include <windows.h>

#include <string>

#include "somike/installer/audio_change.h"

namespace somike::core {

// Pure: what a failure to open a microphone says about its effects. Privacy
// settings, an app that uses it alone or an unplugged device say nothing.
[[nodiscard]] installer::MicTest ClassifyOpenResult(HRESULT hr) noexcept;

struct MicProbeResult {
    installer::MicOpens opens;
    HRESULT error = S_OK;  // of the first mode that failed
};

// Opens and starts the microphone in shared mode, standard and raw, and closes
// it at once; no audio is read. Tries again until `patience_ms` is over, as
// devices need a moment after Windows Audio started.
[[nodiscard]] MicProbeResult ProbeMicrophone(const std::wstring& endpoint_id, DWORD patience_ms);

}  // namespace somike::core
