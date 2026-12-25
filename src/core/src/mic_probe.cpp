#include "somike/core/mic_probe.h"

#include <audioclient.h>
#include <mmdeviceapi.h>
#include <wrl/client.h>

namespace somike::core {

using installer::MicTest;
using Microsoft::WRL::ComPtr;

namespace {

constexpr REFERENCE_TIME kBufferDuration = 200000;  // 20 ms (100 ns units)
constexpr DWORD kRetryMs = 250;

HRESULT OpenOnce(const std::wstring& id, bool raw) {
    ComPtr<IMMDeviceEnumerator> enumerator;
    ComPtr<IMMDevice> device;
    ComPtr<IAudioClient2> client;
    ComPtr<IAudioCaptureClient> capture;
    WAVEFORMATEX* format = nullptr;
    HRESULT hr = ::CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, IID_PPV_ARGS(&enumerator));
    if (SUCCEEDED(hr)) hr = enumerator->GetDevice(id.c_str(), &device);
    if (SUCCEEDED(hr)) hr = device->Activate(__uuidof(IAudioClient2), CLSCTX_ALL, nullptr, &client);
    if (SUCCEEDED(hr) && raw) {
        AudioClientProperties properties{};
        properties.cbSize = sizeof(properties);
        properties.eCategory = AudioCategory_Other;
        properties.Options = AUDCLNT_STREAMOPTIONS_RAW;
        hr = client->SetClientProperties(&properties);
    }
    if (SUCCEEDED(hr)) hr = client->GetMixFormat(&format);
    if (SUCCEEDED(hr)) hr = client->Initialize(AUDCLNT_SHAREMODE_SHARED, 0, kBufferDuration, 0, format, nullptr);
    if (SUCCEEDED(hr)) hr = client->GetService(IID_PPV_ARGS(&capture));
    if (SUCCEEDED(hr)) hr = client->Start();
    if (SUCCEEDED(hr)) client->Stop();
    ::CoTaskMemFree(format);
    return hr;
}

HRESULT Open(const std::wstring& id, bool raw, ULONGLONG deadline) {
    for (;;) {
        const HRESULT hr = OpenOnce(id, raw);
        // Waiting changes nothing about permissions or a missing mode.
        if (SUCCEEDED(hr) || hr == E_ACCESSDENIED || hr == AUDCLNT_E_RAW_MODE_UNSUPPORTED ||
            ::GetTickCount64() >= deadline) {
            return hr;
        }
        ::Sleep(kRetryMs);
    }
}

}  // namespace

MicTest ClassifyOpenResult(HRESULT hr) noexcept {
    if (SUCCEEDED(hr)) {
        return MicTest::Opens;
    }
    switch (hr) {
        case E_ACCESSDENIED:
        case E_OUTOFMEMORY:
        case AUDCLNT_E_DEVICE_IN_USE:
        case AUDCLNT_E_RAW_MODE_UNSUPPORTED:
        case __HRESULT_FROM_WIN32(ERROR_NOT_FOUND):
            return MicTest::Unknown;
        default:
            return MicTest::Fails;
    }
}

MicProbeResult ProbeMicrophone(const std::wstring& endpoint_id, DWORD patience_ms) {
    const ULONGLONG deadline = ::GetTickCount64() + patience_ms;
    const HRESULT standard = Open(endpoint_id, false, deadline);
    // Without the standard mode there is nothing to compare raw mode with.
    const HRESULT raw = SUCCEEDED(standard) ? Open(endpoint_id, true, deadline) : standard;
    return {{ClassifyOpenResult(standard), ClassifyOpenResult(raw)}, FAILED(standard) ? standard : raw};
}

}  // namespace somike::core
