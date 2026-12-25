// The changes somike-apoctl makes to real microphones, for RunAudioChange().
#pragma once

#include <memory>
#include <set>
#include <string>
#include <vector>

#include "somike/installer/audio_change.h"
#include "somike/installer/audio_pause.h"
#include "somike/installer/change_text.h"
#include "somike/installer/endpoint_id.h"
#include "somike/installer/install_plan.h"
#include "somike/installer/service_control.h"
#include "somike/installer/system_install.h"

namespace somike {

[[nodiscard]] bool HasSomike(const installer::EndpointId& id);

using installer::ChangeTexts;
using installer::Explain;
using installer::InstallTexts;
using installer::ReloadTexts;
using installer::UninstallTexts;

// Windows Audio, the trial and the way back; what is written is up to the
// derived classes.
class MicrophoneChange : public installer::IAudioChange {
public:
    explicit MicrophoneChange(std::vector<installer::EndpointId> microphones);

    installer::MicTest Test() override;
    HRESULT Stop() override { return pause_.Stop(); }
    HRESULT Start() override { return pause_.Start(); }
    HRESULT Undo() override;
    bool CanUndo() override;
    bool CanReset() override;
    HRESULT Reset() override;

    [[nodiscard]] const installer::Report& report() const noexcept { return report_; }
    [[nodiscard]] const installer::AudioPause& pause() const noexcept { return pause_; }

protected:
    const std::vector<installer::EndpointId> microphones_;
    installer::Report report_;

private:
    std::vector<installer::EndpointCheckpoint> before_;
    std::set<std::wstring> connected_;  // unplugged microphones cannot be tried
    installer::MicJudge judge_;
    bool tested_ = false;
    const std::unique_ptr<installer::IServiceControl> services_ = installer::WindowsServiceControl();
    installer::AudioPause pause_{*services_, report_};
};

class InstallChange final : public MicrophoneChange {
public:
    InstallChange(const installer::EndpointId& microphone, installer::InstallPlan plan,
                  installer::FxSnapshot before, installer::Strategy strategy);
    HRESULT Apply() override;

private:
    const installer::InstallPlan plan_;
    const installer::FxSnapshot snapshot_;
    const installer::Strategy strategy_;
};

class UninstallChange final : public MicrophoneChange {
public:
    using MicrophoneChange::MicrophoneChange;
    HRESULT Apply() override { return Reset(); }
};

// Only loads the current version of the audio effect.
class ReloadChange final : public MicrophoneChange {
public:
    using MicrophoneChange::MicrophoneChange;
    HRESULT Apply() override { return S_OK; }
};

}  // namespace somike
