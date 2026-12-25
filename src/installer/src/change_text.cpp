#include "somike/installer/change_text.h"

namespace somike::installer {

ChangeTexts InstallTexts() { return {L"Somike is set up on this microphone.", L"nothing was changed"}; }

ChangeTexts UninstallTexts() {
    return {L"Somike was removed. The microphone's original settings are back.", L"Somike was not removed"};
}

ChangeTexts ReloadTexts() { return {L"Windows Audio runs with the current version of Somike.", L"nothing was changed"}; }

std::wstring Explain(ChangeResult result, const ChangeTexts& texts, const std::wstring& reason,
                     const std::vector<std::wstring>& lost) {
    std::wstring text;
    switch (result) {
        case ChangeResult::Done:
            text = texts.done;
            break;
        case ChangeResult::NotStarted:
            text = L"Windows Audio could not be stopped (" + reason + L"), so " + texts.goal + L".";
            if (lost.empty()) {
                text += L" Restart your PC and try again.";
            }
            break;
        case ChangeResult::NotApplied:
            text = L"Windows did not accept the new microphone settings, so " + texts.goal + L".";
            break;
        case ChangeResult::Undone:
            text = L"Windows could not open the microphone afterwards, so it is back to how it was before.";
            break;
        case ChangeResult::Reset:
            text = L"Windows could not open the microphone with Somike, so Somike was removed from it.";
            break;
        case ChangeResult::Broken:
            return L"Windows cannot open this microphone, with or without Somike. Somike is not on it any more. "
                   L"Plug it in again or restart your PC.";
        case ChangeResult::NeedsReboot:
            return L"Windows Audio did not start again. The microphone is back to how it was before. Restart your PC "
                   L"to get sound back.";
        case ChangeResult::Incomplete:
            return L"Some microphone settings could not be put back. Restart your PC, then remove Somike from this "
                   L"microphone.";
    }
    if (!lost.empty()) {
        std::wstring names;
        for (const std::wstring& name : lost) {
            names += (names.empty() ? L"" : L", ") + name;
        }
        text += L" Restart your PC: another audio service did not start again (" + names + L").";
    }
    return text;
}

}  // namespace somike::installer
