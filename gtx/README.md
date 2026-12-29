# How Frame Warp GTX works

[Beta 1](../README.md) · [Install and remove](../docs/GTX-SETUP.md) · [Build and validation](../docs/GTX-VALIDATION.md)

ReShade is the host. The GTX renderer takes a camera the game has already drawn, a newer estimate of the player’s turn, a colour image and optional UI and foreground information. It produces a new view of that picture on the GPU. ANR creates the intermediate pictures in the recommended configuration. The add-on applies the camera correction to eligible real and generated pictures.

**Visual 13** is the internal build identifier for this public beta. The release uses the four-slot implementation. Later queue experiments and fixes under consideration for scope ghosts are outside this build.

## Where the fork starts

[chasmlol’s v0.6.0](https://github.com/chasmlol/reflex2-framewarp-reshade/tree/d102837cb6f0e0f68f7aacf0ce49b64b58a12385) supplies the Cyberpunk and Streamline integration, input capture and calibration, camera and projection math, late-update architecture, the original Spaced timing option, HUD shader work, counters, base cap, extra pictures and ReShade controls. The original [MIT notice](../LICENSE) is retained. The upstream RTX target still exists.

The GTX build selects a different implementation at compile time. [Build selection](../build.bat) and [dependency selection](../scripts/fetch-deps.bat) pick the GTX evaluator and omit NGX. [The shared matrix code](../src/latewarp.cpp) remains available to both implementations. The separate [GTX backend](backend.cpp), [compute shader](warp.h), [generated camera correction](motion.h), [pair tracker](../src/spaced_2x.h) and changes throughout [the host integration](../src/framewarp.cpp) work together. The source includes the earlier native-resolution and foreground work as well as the later pacing and recovery changes.

## 1. Camera and input

- **The game’s reference view.** The integration observes camera constants, tagged resources, feature evaluations and simulation/presentation markers. It associates the rendered axes, field of view, projection, mouse position, depth and game-frame identity with the picture to be updated.
- **A newer turn.** Raw mouse reports are timestamped and accumulated. The original input path also passes reports to the game. The camera estimator measures how many radians a mouse count moves each axis, scores the calibration against observed motion and allows for camera sway. Untrusted axes, impossible turns and stale samples have separate rejection paths.
- **Compatibility with game updates.** Build-specific look and camera hooks are optional. In the tested Cyberpunk build, the log showed camera-based mouse calibration and no draw-ahead hook. The retained [camera profiles](../src/camera_profiles.h), [native camera support](../src/native_cameras.h), controller tracking and prediction depend on the available game interfaces. Mouse turning was the validation target.
- **Timing limits.** The selected report respects the input delay and the report already consumed by the rendered frame. The reported turn estimate counts applied delay once. The GTX path omits camera translation. Walking parallax, gameplay simulation, hit detection and firing remain with the game.

## 2. Getting a usable picture without a DLSS upscale pass

- The add-on can recover the D3D12 device from command lists during resource tagging or feature evaluation. The GTX rotation pass can run without depth when the camera and other required inputs are available.
- The normal depth-copy path is retained. When that path has not supplied a recent evaluation, the GTX path can copy the game’s tagged depth directly. A three-texture ring, sequence numbers, active dimensions and marker-time latching separate new samples from old ones. The fallback uses a 500 ms freshness check and is reset on resource changes.
- Depth provides foreground classification. Its absence removes that protection. Colour, native UI and HUD-free textures are tracked separately, including tags valid only through the corresponding presentation.
- The build links D3D12, DXGI and the Windows shader compiler. It uses the game’s existing integration points without invoking the NVIDIA Latewarp evaluator. No NVIDIA runtime, neural model or frame generator is bundled.

## 3. Real and generated camera timing

| Mechanism | What it does |
| --- | --- |
| Picture identity | Classifies the callbacks belonging to each game frame. Records observed group size as well as requested multiplier. The actual provider may choose a different multiplier. |
| Original and Spaced | Original uses earlier sample offsets for pictures delivered together. Spaced uses live timing and the 2× tracker when phase is known. Unknown phase and unsupported groups retain the appropriate earlier-input fallback. |
| Burst-aware pairs | Keeps separate estimates for short gaps inside a pair and longer gaps across markers. Clock reversal, large gaps, skipped identifiers and implausible cadence reset the estimate. The short recovery path uses two pairs. The continuity path tolerates up to six pairs of contradictory evidence. Some lost callbacks and temporary marker shifts look identical. |
| Even world motion | On compatible first-person Spaced 2× and 3× sequences, interpolates the **correction** between real endpoints. This preserves the rendered picture’s own pose, including sway and recoil. Elapsed mouse travel and a source-sample floor bound the contribution. A generated picture never becomes a real endpoint. |
| Two opportunities to aim | Submission and GPU arrival have independent histories. Real pictures keep their full permitted late correction. A generated picture in a burst can use less of the latest turn so the next picture still has distance to travel. No extra displayed frame is buffered for interpolation. |
| Rejection and recovery | Checks adjacency, group size and part, marker continuity, elapsed time, swap-chain generation, camera epoch, calibration, delay, field of view and finite turn bounds. Missing, skipped or incompatible pictures discard or bypass history. |

The [motion tracker](motion.h) also records within-group and between-group gaps independently. A steady average can otherwise hide a short/long alternation.

## 4. D3D12 rendering and screen edges

1. [The backend](backend.cpp) compiles the embedded HLSL to shader model 5.0, creates a compute pipeline and root signature, and assigns a descriptor heap to each matrix buffer. It binds four input views, one output view, a camera constant buffer and six settings. It dispatches 8 × 8 threads with bounds checks.
2. [The shader](warp.h) projects the destination ray through the late-to-drawn camera matrix at the far plane, accounting for inverted depth. It converts back to texture coordinates and samples the rendered scene. The centre gets full correction over normal turns. Large displacements above 0.18 of the viewport enter a soft limit.
3. The two axes ease independently near their respective screen borders. This reduces folding without making vertical screen position control horizontal motion. The optional edge blur uses the camera matrices and excludes the foreground mask and HUD. The reference run ended at **0.3**.
4. A valid unmasked sample keeps normal hardware filtering. If the desired scene was hidden behind a weapon or outside the original image, only neighbouring evidence is available. Fast turns can stretch or repeat detail.

## 5. Hands, weapons, glass and newly revealed scenery

- **Depth mask.** In first person the usual near threshold is 0.75 m. The compute pass processes 16 × 16 output tiles with a shared halo and row bit masks. A three-pixel disc covers diagonal edges on real depth. Eligible generated pictures can use current and previous depth with a wider six-pixel guard.
- **Weapon tips.** A connected slope test can extend protection toward 1.25 m. Each depth image is checked separately for continuity against a farther background. Detached panels and thin gaps are controls in the [foreground tests](ForegroundTest.cs). Extra protection can hold nearby scenery still. An explicit `framewarp-gun.txt` overrides the automatic range.
- **Scaled masks.** Integer texel-centre mapping handles equal, two-thirds and arbitrary resolution ratios. Mask checks use the active image inside the backing allocation. A fixed destination takes the original composite pixel.
- **Filtering at a silhouette.** A mask gather tests the source footprint. If necessary, the shader classifies the four individual bilinear taps, removes masked contributions and renormalizes the remaining weights. This limits colour leaking from a gun into the background.
- **A fully blocked source.** The shader searches both ways along the displacement, probing adjacent texels before wider steps. It refines and verifies candidate edges against the exact mask. Two visible sides can be interpolated. One side allows limited, low-contrast gradient extension. With no usable evidence it falls back to the destination scene. This replaces the early one-sided fill and blurred multi-tap prototypes.
- **Scopes.** The rim can belong to the foreground while the scenery behind the glass belongs to the world. A reticle drawn into the scene can also move independently of the housing. The code has no general semantic model of a scope lens.

## 6. HUD, markers and generated-frame reconstruction

- **Real pictures.** Use a matching clean scene and the game’s HUD coverage when available. The inherited [HUD rebuild path](../src/hud_rebuild.h) supports recognized shaders. Where coverage is unavailable, estimate it from the brightening and darkening between the composite and the clean scene, with a noise threshold.
- **History.** The GTX `APART_SOURCE` pass packs clean RGB and coverage confidence together. An 8 × 8 group shares a 14 × 14 tile to add a three-pixel fringe around glyphs. The generated fallback uses the alpha actually written into this packed texture.
- **Validation.** History must belong to the immediately preceding real frame and match the mode, multiplier, projection, camera, epoch and resource generation. A missing pair can leave a picture unchanged. This avoids rotating a baked-in interface after a reset.
- **Generated pictures.** `UNHUD_SOURCE` combines the current image with the cached clean background according to coverage. A separate narrow-stroke check looks for a vacated marker up to 16 pixels away on locally quiet surroundings. The normal path keeps the mask in screen space.
- **Composition.** Apply the difference between warped and unwarped scene colour to the composite, scaled by the uncovered fraction of the pixel. Opaque UI stays in place. Partial coverage and stale background detail can leave trails or split a moving image through tinted glass.
- **Experiments.** Optional camera-aligned history requires a compatible view, small FOV change and less than 1 cm of translation per axis. It cannot account for independent object motion. The history candidate used by the tests is separate from the default renderer. HDR and alternate UI paths have code and fixtures, but have no full GTX gameplay validation here.

## 7. Submission, stalls and ownership

- Every accepted submission has an initial valid matrix. The GPU can wait at a fence while a late worker reads newer input. The worker calculates outside the gate lock and checks ownership again before writing. Stale wakeups and an old writer cannot commit to an already released gate.
- A separate guard can release a GPU-reached gate after two observations at least 16 ms apart. Time spent queued before GPU arrival alone does not trigger that short guard. A longer stop remains for stalled work.
- Four submission slots protect in-flight resources. When all are busy, the picture passes through without correction. A skipped real picture can also deprive the next generated pictures of matching HUD history. A later return to full correction can look like a jump.
- Per-presentation tickets expire even on early returns. Newer tags win over late producers. A submitted slot holds the source and destination of deferred copies until completion. Reentrant and concurrent callbacks have explicit rejection and lifetime handling.
- A failed auxiliary signal gets a same-queue retry. Persistent failure disables the affected producer and isolates its outstanding resources. Resize and teardown retry incomplete drains, including at unchanged dimensions. The auxiliary path avoids holding a private swap-chain back-buffer reference and releases the runtime lock before DXGI presentation.
- Idle mouse motion can bypass work. A directory watcher caches override and diagnostic flags with periodic recovery checks. The add-on reports callback durations, idle bypasses, long marker intervals, overlapping calls, busy slots, HUD waits, gate delays, rewrites and fallbacks.

## 8. Controls and developer tools

| Surface | Available functions |
| --- | --- |
| ReShade Add-ons | F10 enable switch, frame generation, multiplier, Original/Spaced, even motion, weapon tips, 0–50 ms input delay, edge blur, counters and a separate real-frame cap. Saved settings use `[FrameWarp]`. |
| OptiScaler ASI | [Menu module](OptiTab.cpp) checks the host API, locates an already-loaded GTX module, then calls the [versioned control interface](Control.h) with a size check. Shows readiness, learning, successful evaluations, failures, compiler status and turn estimate. Offers session controls for F10 state, counter size, delay and generation. It never loads a second warp module. |
| Conditional upstream features | The [base cap](../docs/base-fps.md) limits real frames before generation. Extra frames use a separate presentation path and are disabled during generation. Draw ahead, Page Up/Down prediction tuning and controller controls depend on compatible hooks. No GTX camera translation. |
| Advanced panel | Freeze, zoom, mark uncovered areas, compare draw-ahead gun placement when supported, hide or enlarge counters and record mouse/frame data for up to three minutes. Turn latency uses a refresh estimate when available and otherwise labels GPU completion separately. |
| Paired captures | `framewarp-layers.on` requests up to eight local sets. Depending on the picture, these include input, clean scene, native UI, cached clean and alpha, generated layer, pre-warp scene, overlay, weapon mask, output, raw depth and camera metadata. Capture stalls invalidate timing comparisons. |
| Other diagnostics | `framewarp-hudfind.on` helps identify shader signatures. HUD traces, sequence triggers, burst and buffer dumps, presentation logs, early self-tests, alternate layer ordering, camera history and coverage switches are for debugging. See the [inherited diagnostics](../docs/advanced.md#diagnostics) and the flags in [framewarp.cpp](../src/framewarp.cpp). Do not distribute raw captures, shader dumps or input logs. |
| Development tools | [ReShade staging](Stage-ReShade.ps1) checks both package and host hashes. [The offline suite](test-beta.ps1) runs the camera, queue, shader, GPU and stress checks. Private per-machine installation and rollback scripts stay out of the release. The [setup guide](../docs/GTX-SETUP.md) covers removal without them. |
