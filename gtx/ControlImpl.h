#pragma once
#include "Control.h"

// OptiScaler callbacks only read or update the same atomic settings as F10
// and the ReShade panel. No GPU calls, disk writes or ImGui calls here.
extern "C" __declspec(dllexport) bool FrameWarpGTXControlV1(uint32_t size, gtx_menu::Status* out,
                                                          gtx_menu::Action action, int32_t value)
{
    using gtx_menu::Action;
    if (!out || size != sizeof(*out)) return false;
    switch (action) {
    case Action::Read: break;
    case Action::Enable:
        g_on.store(value != 0);
        say("Frame Warp switched %s (OptiScaler)", value ? "on" : "off");
        break;
    case Action::Counter:
        g_osd_hide.store(value == 0);
        g_osd_big.store(value == 2);
        break;
    case Action::Delay: g_input_delay_ms.store(std::clamp<int>(value,0,INPUT_DELAY_MOST)); break;
    case Action::Generation:
        g_fg_test.store(value ? 3 : 0);
        say("Frame Warp: generated frames %s (OptiScaler)", value ? "enabled" : "disabled");
        break;
    default: return false;
    }
    if (action != Action::Read && action != Action::Counter) {
        g_latency_reset.store(true);
        g_latency_at.store(0);
    }
    auto reading = latency_now();
    out->warped = g_gtx_evaluations.load(std::memory_order_relaxed);
    out->latencyUs = static_cast<uint32_t>(reading.us);
    out->refresh = reading.flip;
    out->delay = g_input_delay_ms.load();
    out->counter = g_osd_big.load() ? 2 : g_osd_hide.load() ? 0 : 1;
    out->enabled = g_on.load();
    out->failed = g_gave_up.load();
    out->learned = g_osd_trusted.load();
    out->generation = g_fg_test.load() != 0;
    out->missingHudCompiler = g_hud_rebuilt.load() == 2;
    return true;
}
