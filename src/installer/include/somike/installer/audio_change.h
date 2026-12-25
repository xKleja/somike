// The order of things when the effects of a microphone change, so that no
// failure leaves a microphone that Windows cannot open.
//
// The configuration is only written while Windows Audio is stopped: the audio
// engine never runs with settings it did not start with. (A half-changed
// microphone failed to open in every app, with the undocumented 0x887C003A.)
// Afterwards the microphone is opened for a moment. If that fails, the way
// back is the same: stop, write, start, try.
#pragma once

#include <windows.h>

#include <vector>

namespace somike::installer {

enum class MicTest { Opens, Fails, Unknown };  // Unknown: e.g. privacy settings, or another app has it alone

class IAudioChange {
public:
    virtual ~IAudioChange() = default;

    // The first call, before anything changes, sets what later calls compare with.
    [[nodiscard]] virtual MicTest Test() = 0;
    // Windows Audio. If Stop() fails, it runs as before.
    [[nodiscard]] virtual HRESULT Stop() = 0;
    [[nodiscard]] virtual HRESULT Start() = 0;
    // Called while Windows Audio is stopped.
    [[nodiscard]] virtual HRESULT Apply() = 0;
    [[nodiscard]] virtual HRESULT Undo() = 0;  // exactly the state before Apply()
    [[nodiscard]] virtual bool CanUndo() = 0;  // false: the settings are the same as before
    // The state from before Somike, when Undo() leads back to a microphone with Somike.
    [[nodiscard]] virtual bool CanReset() = 0;
    [[nodiscard]] virtual HRESULT Reset() = 0;
};

enum class ChangeResult {
    Done,
    NotStarted,   // Windows Audio cannot be stopped; nothing was changed
    NotApplied,   // writing failed; everything is as before
    Undone,       // the microphone did not open; everything is as before
    Reset,        // it did not open with the earlier settings either; it runs without Somike
    Broken,       // it opens neither with nor without Somike; Somike is not on it
    NeedsReboot,  // everything is as before, but Windows Audio does not run
    Incomplete,   // some settings could not be put back
};

[[nodiscard]] ChangeResult RunAudioChange(IAudioChange& change);

// How one microphone opened, in shared mode as most apps use it and in raw
// mode as some voice apps do.
struct MicOpens {
    MicTest standard = MicTest::Unknown;
    MicTest raw = MicTest::Unknown;
};

// Judges a set of microphones. Something that did not work before is no reason
// to go back, unless nothing worked before.
class MicJudge {
public:
    [[nodiscard]] MicTest Judge(const std::vector<MicOpens>& microphones);

private:
    std::vector<MicOpens> before_;
    bool first_ = true;
};

}  // namespace somike::installer
