#pragma once
#include <cstdint>

// Small versioned contract shared by the OptiScaler tab and ReShade add-on.
// No graphics objects or GUI contexts cross the module boundary.
namespace gtx_menu {
enum class Action : uint32_t { Read, Enable, Counter, Delay, Generation };
struct Status {
    uint64_t warped;
    uint32_t latencyUs;
    int32_t delay, counter;
    bool enabled, failed, learned, refresh, generation, missingHudCompiler;
};
using Control = bool (*)(uint32_t size, Status*, Action, int32_t value);
}
