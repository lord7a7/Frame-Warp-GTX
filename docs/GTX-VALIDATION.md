# Beta 1 validation and known limits

[Frame Warp GTX](../README.md) · [Settings and rollback](GTX-SETUP.md) · [Mechanisms](../gtx/README.md)

## What shipped

The public package contains the two files from the tested installation. **Visual 13 beta** is the name the add-on prints at startup. The release label is **Beta 1**. The latest saved settings use **0.3 edge blur**, **10 ms input delay**, **Spaced timing**, **2× requested**, no extra frames and the large counter. In the reference session the OptiScaler tab enabled generated frames.

| File | Bytes | SHA-256 |
| --- | ---: | --- |
| `FrameWarpGTX.addon64` | 453,120 | `c406c6249e48ae36c31968e91279c13df8e20881373394f5c90fd0793c18ff1e` |
| `FrameWarpMenu.asi` | 12,800 | `e363ae01c8b5d9178daa80793580674237da18c48723ed4bbfa55dbfa1b0761c` |

## Gameplay evidence

- Windows 11 x64, GeForce GTX 1650 4 GB, driver 621.47, Cyberpunk 2077 product version 2.5, file version 3.0.5813403. Direct3D 12 at 1920 × 1080, mouse input, SDR.
- ReShade 6.9.1.2251 with full add-on support and [Apex Compute’s ANR FG V.B20](https://github.com/apex-compute/ANR/releases/tag/FG-V.B20). The loader and generator DLLs matched the official full ANR package. OptiScaler reported `v10.0.0-dev (d6b0245)` and the FFX upscaler selection. The configured frame rate limit was 59 FPS.
- The game log registered the add-on, initialized the D3D12 rotation shader without NGX, reported **14,789 warps** and zero reported warp failures in the latest session. It also counted **105 busy-slot bypasses** and **436 HUD-history waits**. Passing a picture through without correcting it can still be visible. The session included both 2× and 3× and changes to settings. These are totals from reporting windows.
- The user judged **ANR 2×** the more stable configuration. No controlled comparison across all generators, click latency measurement, high-speed camera test or universal FPS gain is claimed. A GPU timestamp, a DXGI refresh estimate and a physical display measurement are different endpoints.

## Known visual inconsistencies

**Scope ghosts.** Translucent glass can show two copies of the scenery. On a separate synthetic replay of the Beta 1 path, a single stripe became two on 20 of 20 tinted generated pictures. All 18 real pictures and 10 clear generated pictures retained one stripe. A discrepancy between cached scene detail and the current composite is a plausible cause. The exact in-game optic still needs a layer capture.

**Camera vibration.** An earlier session had 127 full-slot bypasses across 5,070 callbacks in verified 3× windows and zero across 11,014 in comparable 2× windows. During queue pressure, uncorrected pictures can alternate with fully corrected pictures. A four-slot replay of a steady turn produced seven backward steps in 66 pictures under stress. A separate six-slot experiment still had a recovery step when the backlog cleared. Beta 1 keeps the four-slot path. These tests explain a failure mode without identifying every hitch.

**HUD and edges.** The native HUD pair was unavailable in the reference session. Estimated coverage can miss moving markers and can reuse stale scenery under transparent UI. A weapon guard can include nearby scenery. Masking cannot reveal geometry hidden behind the weapon. Large turns can stretch the picture at the sides. See the [troubleshooting table](GTX-SETUP.md#5-verify-and-compare).

**Scope of support.** The test target was one GTX 1650. Other GeForce cards, AMD and Intel hardware, HDR gameplay, untested game patches, controllers and multipliers beyond 3× need independent validation. Some camera hooks depend on game version. The reference run used camera-based calibration without draw ahead. The hard-coded adapter selection in several offline tests is intentional.

## Build and test

Use a Windows x64 checkout, Visual Studio 2022 C++ tools with the Windows SDK, Git for Windows, the .NET Framework x64 C# compiler and Python 3. Run from the source root in PowerShell.

```powershell
.\build.bat --gtx
.\gtx\test-beta.ps1 -Python python
```

The build fetches [ReShade v6.8.0 headers](https://github.com/crosire/reshade/tree/v6.8.0) and [the matching Dear ImGui commit](https://github.com/ocornut/imgui/tree/3912b3d9a9c1b3f17431aebafd86d2f40ee6e59c). The tested ReShade **host** was 6.9.1. GTX compilation skips Streamline’s NGX SDK and produces `build\FrameWarpGTX.addon64` and `build\FrameWarpMenu.asi`. The plain `build.bat` command targets upstream RTX.

The full test command writes measurements under `build\beta-tests`. Use `-Quick` for six stress cases while keeping the other suites. Close GPU-intensive applications for benchmark runs. These tests create synthetic scenes and do not launch Cyberpunk.

### Results on the reference card

| Test | Observation |
| --- | --- |
| [Motion and queue](../gtx/test-motion.cmd) | Passed 2,520 submission and late camera matrices, 120 GPU motion readbacks, 192 gate submissions, marker and epoch changes, dropped callbacks, stale input, delayed ownership, resize and recovery cases. |
| [Burst cadence](../gtx/CadenceTest.h) | A 45 px pan with a 1.37 ms gap moved 43.221 then 1.781 px with the earlier correction, and 22.486 then 22.515 px with even motion. A separately moving foreground moved 4 px on both steps. |
| [Foreground](../gtx/test-foreground.cmd) | 72 sloped weapon cases, 128 displaced poses, 24 wall, slat, step and gap controls, and 48 R32/R16 depth cases. Protection removed the measured misses in the 72 sloped cases. It also held 105,028 additional guard samples in the displaced cases. |
| [Geometry](../gtx/test-visual.cmd) and [sequences](../gtx/test-sequence.cmd) | The 64-picture sequence counted 1,705,211 valid samples, zero mismatches on those samples and zero moved foreground pixels. Holes are evaluated separately. |
| [Layers](../gtx/test-layers.cmd) and [history](../gtx/test-history.cmd) | A moving grid exposed residual marker columns in the default path from a four-pixel offset. Camera-aligned and history tests are experimental controls. |
| [D3D12 native pass](../gtx/test-native.cmd) | 0.379 ms median and 0.381 ms p95 for the 1080p HUD and mask dispatch plus output transition in one 28-sample run. This excludes copies, generation, earlier passes, synchronization and presentation. |
| [GPU](../gtx/test-gpu.cmd), [turn](../gtx/test-turn.cmd), [pass combinations](../gtx/test-passes.cmd) and [stress](../gtx/test-stress.cmd) | Pipeline creation, pixel comparisons, readback and pass combinations ran successfully. All 600 stress cases met their median targets in the release run. All 280 HUD-plus-mask cases with a p95 target met 1.50 ms. |

The suites use both D3D11 shader fixtures and direct D3D12 submissions. A comparison of the installed files against a clean build found identical bytes after ignoring only the PE COFF and debug-directory timestamps. Other toolchain versions can change generated code. **Always use the exact, unmodified hashes above for downloads.**

## Reproduce a local comparison

Start in the same save at the same resolution and generator settings. Pan across a vertical object, aim at a high-contrast target, then reverse direction. Compare F10 on and off. Record the actual multiplier, timing mode and whether the artifact follows the gun, a HUD marker or the view inside the sight.

For image diagnosis only, an empty `framewarp-layers.on` next to the add-on triggers up to eight sets of layers. Keep panning during capture. Remove the trigger if you stop early. Compare the incoming `presented` picture with `prewarp` or `clean`, the coverage alpha, `weapon-mask` and `warped` output. The capture can hitch and write hundreds of MB. Keep raw captures local and do timing comparisons separately.
