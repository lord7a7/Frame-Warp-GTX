# Frame Warp GTX · Credits and notices

## Project foundation

Frame Warp GTX is an independent fork of [chasmlol’s Reflex 2 FrameWarp for ReShade](https://github.com/chasmlol/reflex2-framewarp-reshade), based on [v0.6.0 at d102837](https://github.com/chasmlol/reflex2-framewarp-reshade/tree/d102837cb6f0e0f68f7aacf0ce49b64b58a12385). The original Cyberpunk integration, camera math, input calibration, late-update architecture, HUD handling, timing options and controls made this port possible. The original copyright and MIT terms are in [LICENSE](LICENSE).

The GTX fork adds its own Direct3D 12 rotation renderer, generated-picture motion correction, depth acquisition paths, weapon and HUD reconstruction, queue management, diagnostics, test suites and optional OptiScaler controls. The main add-on and original project code use the project’s MIT terms. The separate menu and third-party files retain the terms below.

## Build dependencies and optional menu

- [ReShade](https://github.com/crosire/reshade/tree/v6.8.0) by Patrick Mours and contributors supplies the host API. The add-on uses the v6.8.0 headers. See [ReShade’s BSD notice](gtx/licenses/ReShade.txt).
- [Dear ImGui](https://github.com/ocornut/imgui/tree/3912b3d9a9c1b3f17431aebafd86d2f40ee6e59c) by Omar Cornut and contributors supplies the overlay API used with ReShade. See [the MIT notice](gtx/licenses/Dear-ImGui.txt).
- The optional `FrameWarpMenu.asi` uses the [OptiScaler plugin API version 1](https://github.com/optiscaler/OptiScaler/blob/df8a8f1300f96448f34cb7848891dce007d70839/plugin_sdk/optiscaler_plugin.h). The included header comes from that specific revision. The standalone menu is distributed under [GNU GPL version 3](gtx/OptiScaler-LICENSE.txt). Its corresponding source and build command are included in the release ZIP. In the repository, see [OptiTab.cpp](gtx/OptiTab.cpp), [Control.h](gtx/Control.h), [optiscaler_plugin.h](gtx/optiscaler_plugin.h) and [build.bat](build.bat). The ReShade add-on can run without this menu.

## Separate downloads

[Apex Compute’s Apex Neural Rendering](https://github.com/apex-compute/ANR) supplies the recommended frame generator. [OptiScaler](https://github.com/optiscaler/OptiScaler) provides the loader and provider selection. [ReShade](https://reshade.me/) hosts the add-on. Their runtimes, Microsoft’s shader compiler, NVIDIA runtime files and game assets are not redistributed in this beta.

This is a community project. No sponsorship or endorsement by the upstream maintainer, CD PROJEKT RED, NVIDIA, Apex Compute, OptiScaler or ReShade is implied.
