#include "microphone_change.h"

#include <algorithm>
#include <utility>

#include "somike/common/hresult.h"
#include "somike/core/audio_devices.h"
#include "somike/core/mic_probe.h"

namespace somike {

namespace inst = somike::installer;

namespace {

constexpr DWORD kFirstTestMs = 500;
constexpr DWORD kTestMs = 6000;  // USB microphones need a moment after Windows Audio started

}  // namespace

bool HasSomike(const inst::EndpointId& id) {
    return inst::QueryInstallState(inst::ReadFxSnapshot(id)) != inst::InstallState::NotInstalled;
}

MicrophoneChange::MicrophoneChange(std::vector<inst::EndpointId> microphones)
    : microphones_(std::move(microphones)) {
    for (const inst::EndpointId& id : microphones_) {
        before_.push_back(inst::SaveCheckpoint(id));
    }
    for (const core::AudioEndpoint& endpoint : core::EnumerateCaptureEndpoints()) {
        connected_.insert(endpoint.id);
    }
}

inst::MicTest MicrophoneChange::Test() {
    std::vector<inst::MicOpens> opens;
    for (const inst::EndpointId& id : microphones_) {
        if (!connected_.contains(id.full)) {
            opens.push_back({});
            continue;
        }
        const core::MicProbeResult result = core::ProbeMicrophone(id.full, tested_ ? kTestMs : kFirstTestMs);
        if (result.opens.standard != inst::MicTest::Opens || result.opens.raw == inst::MicTest::Fails) {
            report_.push_back((tested_ ? L"Opening the microphone: " : L"Opening the microphone before the change: ") +
                              win32::FormatHResult(result.error));
        }
        opens.push_back(result.opens);
    }
    tested_ = true;
    return judge_.Judge(opens);
}

HRESULT MicrophoneChange::Undo() {
    HRESULT result = S_OK;
    for (std::size_t i = 0; i < microphones_.size(); ++i) {
        if (const HRESULT hr = inst::RestoreCheckpoint(microphones_[i], before_[i], report_); FAILED(hr)) {
            result = hr;
        }
    }
    return result;
}

bool MicrophoneChange::CanUndo() {
    for (std::size_t i = 0; i < microphones_.size(); ++i) {
        const inst::FxSnapshot now = inst::ReadFxSnapshot(microphones_[i]);
        const inst::FxSnapshot& before = before_[i].effects;
        if (now.fx_values != before.fx_values || now.disable_sysfx != before.disable_sysfx) {
            return true;
        }
    }
    return false;
}

bool MicrophoneChange::CanReset() { return std::any_of(microphones_.begin(), microphones_.end(), HasSomike); }

HRESULT MicrophoneChange::Reset() {
    HRESULT result = S_OK;
    for (const inst::EndpointId& id : microphones_) {
        if (const HRESULT hr = inst::RestoreEndpoint(id, report_); FAILED(hr)) {
            result = hr;
        }
    }
    return result;
}

InstallChange::InstallChange(const inst::EndpointId& microphone, inst::InstallPlan plan, inst::FxSnapshot before,
                             inst::Strategy strategy)
    : MicrophoneChange({microphone}), plan_(std::move(plan)), snapshot_(std::move(before)), strategy_(strategy) {}

HRESULT InstallChange::Apply() {
    return inst::ApplyInstallPlan(microphones_.front(), snapshot_, plan_, strategy_, report_);
}

}  // namespace somike
