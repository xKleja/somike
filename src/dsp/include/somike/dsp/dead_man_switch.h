#pragma once

#include <atomic>
#include <cstdint>

namespace somike::dsp {

// Ends the audio when the thread that controls it stops answering. The audio
// threads run on their own and would otherwise keep a hung app live, with the
// user's voice muted, for as long as the process exists.
class DeadManSwitch {
public:
    explicit DeadManSwitch(std::uint64_t timeout_ms) noexcept : timeout_ms_(timeout_ms) {}

    // The controlling thread, regularly.
    void KeepAlive(std::uint64_t now_ms) noexcept { last_ms_.store(now_ms, std::memory_order_relaxed); }
    // The audio threads.
    [[nodiscard]] bool Alive(std::uint64_t now_ms) const noexcept {
        const std::uint64_t last = last_ms_.load(std::memory_order_relaxed);
        return now_ms <= last || now_ms - last <= timeout_ms_;
    }

private:
    const std::uint64_t timeout_ms_;
    std::atomic<std::uint64_t> last_ms_{0};
};

}  // namespace somike::dsp
