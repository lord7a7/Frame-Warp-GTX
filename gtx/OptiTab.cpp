// Compiled as a separate OptiScaler ASI. The GTX add-on is loaded by
// ReShade, which may start later or be absent. Never load it here.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <cstdio>
#include "optiscaler_plugin.h"
#include "Control.h"

using namespace gtx_menu;
static const OptiPluginApi* ui;
struct Module {
    HMODULE handle = nullptr;
    Module() { GetModuleHandleExW(0, L"FrameWarpGTX.addon64", &handle); }
    ~Module() { if (handle) FreeLibrary(handle); }
};

static void Draw(void*) {
    Module mod;
    Control call = mod.handle ? reinterpret_cast<Control>(GetProcAddress(mod.handle,"FrameWarpGTXControlV1")) : nullptr;
    Status s{};
    ui->Section("Frame Warp GTX");
    if (!call || !call(sizeof(s), &s, Action::Read, 0)) {
        ui->TextColored(1.0f,0.7f,0.25f,1.0f,"Waiting for the GTX add-on");
        ui->Text("Load a save. If this message stays here, check the ReShade log.");
        return;
    }
    if (s.failed) {
        ui->TextColored(1,0.4f,0.4f,1,"Warp failed. Check the ReShade log before testing.");
        return;
    }
    if (ui->Checkbox("Enable Frame Warp  (F10)", &s.enabled))
        call(sizeof(s), &s, Action::Enable, s.enabled);
    ui->ItemTooltip("Updates the camera as you turn. Game simulation and click timing stay unchanged.");
    if (!s.enabled) ui->TextDisabled("Off. Press F10 to compare during play.");
    else if (!s.warped) ui->Text("Waiting for a first warp. Close the menu and pan the mouse.");
    else if (!s.learned) ui->Text("Learning mouse movement...");
    else ui->TextColored(0.45f,0.9f,0.65f,1,"On");
    char line[120];
    std::snprintf(line,sizeof(line),"Successful warp evaluations this session: %llu",
                  static_cast<unsigned long long>(s.warped));
    ui->TextDisabled(line);
    if (s.missingHudCompiler) ui->Text("HUD separation needs the DirectX shader compiler.");

    ui->Section("Turn latency");
    const char* modes[] = {"Hidden", "Compact", "Large"};
    if (ui->Combo("Counter", &s.counter, modes, 3, nullptr))
        call(sizeof(s), &s, Action::Counter, s.counter);
    if (s.latencyUs) {
        std::snprintf(line,sizeof(line),"%s: %.1f ms",s.refresh?"Turn to refresh":"Turn to GPU",s.latencyUs/1000.);
        ui->Text(line);
    } else ui->TextDisabled("Pan steadily with the menu closed to collect samples.");
    if (ui->SliderInt("Input delay", &s.delay, 0, 50, "%d ms"))
        call(sizeof(s), &s, Action::Delay, s.delay);
    ui->ItemTooltip("Use 0 ms for the fastest response. Higher values deliberately delay the camera.");
    ui->Section("Frame generation");
    if (ui->Checkbox("Allow generated frames during warp", &s.generation))
        call(sizeof(s), &s, Action::Generation, s.generation);
    ui->TextDisabled("Keep the game's DLSS Frame Generation setting on for HUD separation. Leave this box off for the first test.");
    ui->Spacing();
    ui->TextDisabled("Changes on this tab apply immediately for this session.");
}

extern "C" __declspec(dllexport) bool OptiPluginInit(const OptiPluginApi* api, OptiPlugin* plugin) {
    if (!OPTI_API_HAS(api,RegisterTab) || api->version<1 || !OPTI_API_HAS(api,Section) ||
        !OPTI_API_HAS(api,TextColored) || !OPTI_API_HAS(api,Text) || !OPTI_API_HAS(api,TextDisabled) ||
        !OPTI_API_HAS(api,Checkbox) || !OPTI_API_HAS(api,Combo) || !OPTI_API_HAS(api,SliderInt) ||
        !OPTI_API_HAS(api,ItemTooltip) || !OPTI_API_HAS(api,Spacing)) return false;
    ui=api;
    return api->RegisterTab(plugin,"Frame Warp","GTX camera warp and turn latency",Draw,nullptr);
}
