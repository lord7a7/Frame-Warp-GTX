# Frame Warp GTX

**Beta 1 · Cyberpunk 2077 · Windows x64 · Direct3D 12**

Frame Warp GTX updates the view with newer mouse movement just before a picture is shown. A turn can start showing up on screen while the game is still working on its next frame. The first playable beta runs on a **GeForce GTX 1650 4 GB** without NVIDIA’s NGX Latewarp runtime.

**[Download Beta 1](https://github.com/lord7a7/Frame-Warp-GTX/releases/download/v0.1.0-beta.1/Frame-Warp-GTX-Beta-1.zip)** · [Setup and removal](docs/GTX-SETUP.md) · [What changed](gtx/README.md) · [Tests and limitations](docs/GTX-VALIDATION.md)

> [!IMPORTANT]
> **This is a beta with known visual inconsistencies.** The view through a scope can double. HUD markers can leave trails, and scenery can stick to a weapon or stretch at the edges during a fast turn. Short bursts of camera shake are more likely at 3×. If you see one, return to 2× or press **F10** to turn the warp off.

## Start with ANR at 2×

**Frame Warp GTX worked best with [Apex Neural Rendering (ANR)](https://github.com/apex-compute/ANR) at 2× in our playtesting.** ANR generates the intermediate pictures. Frame Warp GTX decides how far the view should turn on each one. The reference setup uses [OptiScaler](https://github.com/optiscaler/OptiScaler), [ReShade with full add-on support](https://reshade.me/) and a mouse at 1920 × 1080.

1. Get ANR working first. Leave OptiScaler in place as `dxgi.dll`. Follow the [GTX setup guide](docs/GTX-SETUP.md) to load ReShade alongside it.
2. Install `FrameWarpGTX.addon64` beside `Cyberpunk2077.exe`. The OptiScaler **Frame Warp** tab is an optional second component. Load only one Frame Warp add-on.
3. Enable frame generation in the game and in Frame Warp. Choose **2×**, **Spaced** and **Even world motion**. Start with **Protect weapon tips** on. The [tested settings](gtx/FrameWarp-beta-1.ini.example) include 10 ms input delay and 0.3 edge blur.
4. Load a save, close the overlays and turn slowly past a doorway. Compare with **F10**. The world should turn while the gun, hands and HUD stay anchored.

This changes the camera view. Game simulation, hit detection and click timing still run at the game’s own pace. GTX camera correction is rotational. Other GPUs, game builds, HDR, controllers and other frame generators need separate testing. Use only in offline single-player.

## What runs inside the add-on

ReShade loads the module. The fork supplies its own rendering path from the late camera update to the final pixels.

- **D3D12 compute renderer.** A custom HLSL shader projects rays back into the rendered view, filters out weapon pixels and limits the stretch at the borders. The GTX build skips the NGX SDK and `nvngx_latewarp.dll`.
- **Camera timing for generated pictures.** A tracker distinguishes tightly grouped callbacks from the gaps between real frames. Separate camera endpoints at submission and GPU arrival keep an intermediate turn from spending all the movement on the first picture.
- **Native-resolution and foreground handling.** Device and depth information can come from game tags without a DLSS upscale pass. Two depth samples, when available, help protect moving weapon silhouettes. A connected-depth test follows narrow barrels and sights.
- **HUD reconstruction.** A history of the clean scene and estimated HUD coverage helps keep text, glyphs and markers stable on generated pictures. Missing or incompatible history makes the add-on pass a picture through.
- **Queue and recovery work.** Each submission starts with a valid camera. Fence ownership checks, a separate guard, bounded reuse and an idle path keep delayed work from overwriting a newer submission.
- **Controls and diagnostics.** A separate OptiScaler menu talks to the add-on through a versioned interface. The ReShade panel, paired layer captures, timing logs and offline GTX tests cover both visual quality and timing.

The [mechanism guide](gtx/README.md) covers the complete pipeline, inherited controls, experimental options and known tradeoffs. The [validation notes](docs/GTX-VALIDATION.md) distinguish gameplay observations from synthetic GPU measurements.

## Origin and credit

This is an independently maintained fork of **[chasmlol’s Reflex 2 FrameWarp for ReShade, v0.6.0](https://github.com/chasmlol/reflex2-framewarp-reshade/releases/tag/v0.6.0)**. The original project made this work possible. Its Cyberpunk integration, camera math, input tracking, late-update design, HUD work and ReShade controls form the foundation. The GTX branch replaces the NVIDIA warp evaluator and extends the input, timing, foreground, compositing and GPU synchronization paths around it.

The upstream RTX target and installer remain in the source tree for reference. For this beta, use the GTX download above or build with `.\build.bat --gtx`. The upstream setup executable targets the RTX path.

[Source build and tests](docs/GTX-VALIDATION.md#build-and-test) · [Third-party notices](NOTICE.md) · [Report a GTX issue](https://github.com/lord7a7/Frame-Warp-GTX/issues/new)
