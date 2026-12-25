#include "somike/installer/audio_change.h"

#include <algorithm>
#include <optional>

namespace somike::installer {

namespace {

// Stops Windows Audio, writes earlier settings, starts it and tries the
// microphone. A result ends the change; nullopt: it still does not open.
std::optional<ChangeResult> GoBack(IAudioChange& change, HRESULT (IAudioChange::*write)(), ChangeResult result) {
    // Even if it cannot be stopped now, the settings have to be right for the next start.
    const bool stopped = SUCCEEDED(change.Stop());
    const bool written = SUCCEEDED((change.*write)());
    const bool running = stopped && SUCCEEDED(change.Start());
    if (!written) {
        return ChangeResult::Incomplete;
    }
    if (!running) {
        return ChangeResult::NeedsReboot;
    }
    return change.Test() == MicTest::Fails ? std::nullopt : std::optional(result);
}

}  // namespace

ChangeResult RunAudioChange(IAudioChange& change) {
    const MicTest before = change.Test();
    if (FAILED(change.Stop())) {
        return ChangeResult::NotStarted;
    }
    const bool applied = SUCCEEDED(change.Apply());
    const bool undone = applied || SUCCEEDED(change.Undo());
    if (FAILED(change.Start())) {
        const bool back = applied ? SUCCEEDED(change.Undo()) : undone;
        return back ? ChangeResult::NeedsReboot : ChangeResult::Incomplete;
    }
    if (!applied) {
        return undone ? ChangeResult::NotApplied : ChangeResult::Incomplete;
    }
    if (change.Test() != MicTest::Fails) {
        return ChangeResult::Done;
    }

    if (before != MicTest::Fails && change.CanUndo()) {
        if (const auto result = GoBack(change, &IAudioChange::Undo, ChangeResult::Undone)) {
            return *result;
        }
    }
    if (change.CanReset()) {
        if (const auto result = GoBack(change, &IAudioChange::Reset, ChangeResult::Reset)) {
            return *result;
        }
    }
    return ChangeResult::Broken;
}

MicTest MicJudge::Judge(const std::vector<MicOpens>& microphones) {
    const auto any = [&](MicTest wanted) {
        return std::any_of(microphones.begin(), microphones.end(),
                           [&](const MicOpens& mic) { return mic.standard == wanted; });
    };
    if (first_) {
        first_ = false;
        before_ = microphones;
        return any(MicTest::Opens) ? MicTest::Opens : any(MicTest::Fails) ? MicTest::Fails : MicTest::Unknown;
    }
    const bool nothing_worked = std::none_of(before_.begin(), before_.end(), [](const MicOpens& mic) {
        return mic.standard == MicTest::Opens;
    });
    for (std::size_t i = 0; i < microphones.size() && i < before_.size(); ++i) {
        const bool standard = microphones[i].standard == MicTest::Fails &&
                              (nothing_worked || before_[i].standard != MicTest::Fails);
        const bool raw = microphones[i].raw == MicTest::Fails && before_[i].raw == MicTest::Opens;
        if (standard || raw) {
            return MicTest::Fails;
        }
    }
    return any(MicTest::Opens) ? MicTest::Opens : MicTest::Unknown;
}

}  // namespace somike::installer
