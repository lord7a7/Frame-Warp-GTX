# Frame Warp GTX · Beta 1 setup

**For Cyberpunk 2077 on Windows x64, Direct3D 12, offline single-player.** The tested machine used a GTX 1650 4 GB at 1080p with a mouse. ANR at **2×** gave the best experience in our playtesting. Expect some visual inconsistencies, especially looking through scopes, moving HUD elements, fast turns and weapon edges. The camera can shake briefly under heavy load at 3×.

[Download the named beta ZIP](https://github.com/lord7a7/Frame-Warp-GTX/releases/tag/v0.1.0-beta.1) · [How it works](https://github.com/lord7a7/Frame-Warp-GTX/blob/v0.1.0-beta.1/gtx/README.md) · [Test results](https://github.com/lord7a7/Frame-Warp-GTX/blob/v0.1.0-beta.1/docs/GTX-VALIDATION.md)

## Before copying anything

1. Close the game. Extract `Frame-Warp-GTX-Beta-1.zip` to a temporary folder outside the game. GitHub’s automatic source archives require a build.
2. Find the folder containing `Cyberpunk2077.exe`, normally `Cyberpunk 2077\bin\x64`. This guide calls it the game folder. Back up `OptiScaler.ini`, `ReShade.ini` and any files you plan to replace, outside that folder.
3. Check for other Frame Warp add-ons. Move any previous `FrameWarp.addon64` or `FrameWarpGTX.addon64` to the backup. Keep only one active. Leave shared mod files and existing loaders alone. Skip the upstream RTX installer, NGX compatibility helper and NVIDIA late-warp DLL.
4. The two binaries in this beta are unsigned. Check the published SHA-256 values on the release page. Only install files from sources you trust.

## 1. Start with working frame generation

Follow [Apex Compute’s ANR instructions](https://github.com/apex-compute/ANR#anr-fg-beta). Use its full package for a game without OptiScaler or its add-on package for an existing compatible installation. The reference setup used [ANR FG V.B20](https://github.com/apex-compute/ANR/releases/tag/FG-V.B20) with Apex OptiScaler. Keep OptiScaler as `dxgi.dll`. The ANR and OptiScaler binaries are separate downloads.

In the game, use the NVIDIA / DLSS Frame Generation switch exposed through OptiScaler. ANR handles frame generation on the reference GTX system. Check the provider and **2×** selection in OptiScaler and confirm that a new `nr_fg-*.log` appears under `OptiScaler\custom\Apex Neural Rendering FG\dlssg`. A line with `multi-frame count 1 (2X)` means one generated picture per real frame. This setup does not give a GTX card native DLSS support.

Confirm that the game runs before adding the warp. Exit fully.

## 2. Load ReShade alongside OptiScaler

Use the **64-bit full add-on** edition of [ReShade](https://reshade.me/). The tested host is **6.9.1**. Skip staging if this host is already working through OptiScaler. Never replace OptiScaler’s `dxgi.dll` with another loader.

- **Staging helper.** From the extracted beta folder, open PowerShell, review `Stage-ReShade.ps1` and run `.\Stage-ReShade.ps1`. It downloads the pinned 6.9.1 full add-on package from reshade.me, verifies the package and DLL hashes, and extracts only `staged\d3d12-ReShade64.dll`. It neither runs the installer nor changes game files. You can supply the official installer you already downloaded with `-SetupFile ".\ReShade_Setup_6.9.1_Addon.exe"`. If verification fails, stop and check the package.
- **Manual alternative.** From the same [full add-on installer](https://reshade.me/downloads/ReShade_Setup_6.9.1_Addon.exe), extract `ReShade64.dll` with an archive tool and name it `d3d12-ReShade64.dll`. Its tested SHA-256 is `df86e94e6ed75c8cc19866a33064ca6467e6122f8bcdb595f8d234241540852b`.

Put that DLL next to `Cyberpunk2077.exe`. Edit the existing `[Plugins]` section in `OptiScaler.ini` and set `LoadReshade = true`. Keep the rest of the file and avoid loading a second ReShade instance. If your existing mod setup uses a different loader chain, resolve that first.

## 3. Add the warp and optional menu

Copy **`FrameWarpGTX.addon64`** from the beta folder next to `Cyberpunk2077.exe`. This is the only required Frame Warp binary.

For the optional **Insert → Plugins → Frame Warp** tab, copy `Optional\FrameWarpMenu.asi` into the ASI directory already configured under `[Plugins]` → `Path` in `OptiScaler.ini`. With the reference loader’s default path, that is `OptiScaler\plugins`. Enable `LoadAsiPlugins = true` in that section. Review any other ASIs in that directory first because the loader can activate them too. Keep your existing plugin path. The menu needs an OptiScaler build with the plugin tab API. ReShade’s controls work without the ASI.

Typical layout with the default ASI path

```text
Cyberpunk 2077\bin\x64\
    Cyberpunk2077.exe
    dxgi.dll                         OptiScaler
    OptiScaler.ini
    d3d12-ReShade64.dll              ReShade with full add-on support
    FrameWarpGTX.addon64             Beta 1
    OptiScaler\
        custom\Apex Neural Rendering FG\...
        plugins\FrameWarpMenu.asi    Optional
```

If the HUD compiler is reported missing, the optional native HUD path can use Microsoft’s matching x64 `dxcompiler.dll` and `dxil.dll` from a compatible Windows SDK or [DirectX Shader Compiler release](https://github.com/microsoft/DirectXShaderCompiler/releases). Preserve existing game files. Native coverage also depends on recognizing the game shaders. The tested session used estimated HUD coverage.

## 4. Match the tested settings

Start the game and load a save. Open ReShade with **Home** and look under **Add-ons → Frame Warp GTX**. Overlay keys can be remapped.

| Setting | Starting value |
| --- | --- |
| Frame Warp | On. **F10** toggles it during play. |
| Frame generation | On. Keep the game’s switch on too. |
| Multiplier and timing | **2×**, **Spaced**. Confirm the actual multiplier in ANR. |
| Even world motion (2x / 3x) | On. Appears with Spaced timing. |
| Protect weapon tips | On. An explicit `framewarp-gun.txt` overrides it. |
| Extra frames | Off. ANR supplies the intermediate pictures. |
| Edge blur | **0.3**. Try 0 if fine details smear. |
| Input delay | **10 ms** as played. This deliberately delays the camera. Try 0 ms for the newest permitted input. |
| Base FPS cap | Off in Frame Warp. The reference used a 59 FPS limit in OptiScaler. Avoid stacking limiters. |
| Advanced controls | Normal view, freeze and zoom off. |

Alternatively, merge the values from `FrameWarp-beta-1.ini.example` into the existing `[FrameWarp]` section of `ReShade.ini` while the game is closed. The example reproduces the saved settings. The tested session also enabled **Allow generated frames during warp** through the OptiScaler tab. That tab changes the current session. Use ReShade’s **Frame generation** checkbox to save the choice. The two controls operate the same switch.

## 5. Verify and compare

Close the overlays. Pan slowly past a high-contrast object, stop, reverse direction and aim through a scope. Toggle **F10** on the same route. The warp changes the camera’s response to a turn. It cannot change the game’s simulation or click timing.

Check `ReShade.log` after a turn. The reference run reported `D3D12 rotation shader ready (no NGX)` and `Visual 13 beta ready`, followed by increasing warp counts. Visual 13 is the internal name of Beta 1. The green counter and the latency estimate are diagnostic aids. Neither proves a specific monitor latency.

| Symptom | Check |
| --- | --- |
| Missing add-on or stalled startup | Verify one full add-on ReShade host, one warp module, matching x64 files and the loader settings. Remove the new files to isolate conflicts. A missing MSVC runtime can be installed from [Microsoft](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist). |
| Menu says it is waiting | Verify that the file kept its name `FrameWarpGTX.addon64`. The optional tab only talks to an already-loaded module. |
| No correction after loading | Turn with the mouse while the overlays are closed. Look for camera, input trust and HUD history messages. The game build must supply compatible camera information. |
| Generation stops or feels uneven | Check both generation switches, confirm the actual ANR mode and try 2× Spaced. F10 is an immediate comparison. |
| Scope doubles or HUD trails | This is a known beta limitation. Compare with F10 off and include the exact sight, movement and multiplier in a report. |
| Scenery sticks to the barrel | Try switching **Protect weapon tips** off. This can let thin parts of the weapon move. |
| Camera shakes at 3× | Return to 2×. Check for messages about all four warp slots being busy or waiting for HUD history. |

## Remove or roll back

Exit the game completely. Remove the beta’s `FrameWarpGTX.addon64` and, if installed, `FrameWarpMenu.asi`. Restore the prior files and INI values from your backup. Only remove the ReShade host if you added it for this beta and nothing else needs it. Leave existing game, ANR and OptiScaler files in place. Their own installers handle their removal.

[Report a GTX issue](https://github.com/lord7a7/Frame-Warp-GTX/issues/new) with game and driver versions, GPU, resolution, generator and multiplier, timing mode, and the shortest steps to reproduce. Share only relevant log excerpts after removing names and paths. Raw captures can contain input data and gameplay images.
