#pragma once

#include <windows.h>

#include <string>
#include <vector>

namespace somike::core {

// A process that owns an audio session on some device.
struct AudioSource {
    DWORD process_id = 0;
    std::wstring executable;    // "Spotify.exe"
    std::wstring image_path;    // full path of the executable
    bool active = false;        // playing or recording right now
};

// Enumerates audio sessions on all active render endpoints, merged per
// process, active ones first. Excludes system sounds and the calling process.
// The calling thread must have COM initialised.
[[nodiscard]] std::vector<AudioSource> EnumerateAudioSources();

// The same for microphones: processes with a session on any active capture
// endpoint. `active` means the process is recording right now. Read-only: no
// microphone is opened.
[[nodiscard]] std::vector<AudioSource> EnumerateMicrophoneUsers();

// True if another process records from this microphone right now.
[[nodiscard]] bool IsMicrophoneInUse(const std::wstring& endpoint_id);

}  // namespace somike::core
