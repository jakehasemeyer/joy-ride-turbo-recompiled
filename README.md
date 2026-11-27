# Joy Ride Turbo: Recompiled (PC Port)

An experimental native Windows x64 static recompilation port & PC Builder for **Joy Ride Turbo** (Xbox 360 XBLA, Title ID `5841125E`), powered by [**ReXGlue SDK**](https://github.com/rexglue/rexglue-sdk) and Xbox 360 Avatars [**Powered by 360sona**](https://360sona.com).

> **Legal Notice:** This repository contains **zero copyrighted Xbox 360 game dumps, ROMs, executables, or recompiled game code**. You must supply your own legally dumped Xbox 360 copy of *Joy Ride Turbo* (STFS `LIVE` package or extracted `default.xex` + game files) to build and run the native PC executable.

## Features
- **Interactive PC Builder GUI (`builder/JoyRideTurboBuilder.cs`):**
  - Guides you through selecting your legal Xbox 360 dump, checking **Installed Requirements**, configuring **Graphics & FPS** (30–240 FPS, resolution scale, D3D12/Vulkan, FXAA, MSAA), customizing **Keyboard & Controller Controls**, previewing your **3D Xbox 360 Avatar** (interactive 360° orbit, Full Body / Bust, Wave / Idle), and compiling `joy_ride_turbo.exe` locally.
- **Xbox 360 Avatar Support ([Powered by 360sona](https://360sona.com)):**
  - Load any Xbox 360 Gamertag's live avatar or roll a random plain-clothes driver with zero Xbox 360 NAND system files required.
  - Full 71-joint skeleton alignment, packed `HEND3N` (`10_11_11`) vertex normals, and 3D preview inside the PC Builder.
- **120+ FPS Native Timing & Physics (1440p default):**
  - Default **120 FPS** (`--gpu.frame_limit=120.0`), configurable to **30 / 60 / 120 / 144 / 165 / 240 FPS** or uncapped (`0`).
  - Dynamic startup patching of all 22 guest `.rdata` fixed-timestep constants (`1/30` → `1/target_fps`).
  - `PhysicsWorld::Step` (`sub_826F8EF0`) substepper & Havok `hkpSolverInfo::m_tau` scaling so kart physics and collisions stay at exact `1.00×` Xbox 360 speed from 30 to 240 FPS.
  - VBlank pacing (`sub_8230EE60`) and precision host frame pacer in `D3DDevice_Swap` (`sub_825D2E58`).
- **Graphics Enhancements & ReXGlue SDK Fixes (`patches/rexglue_gpu_fixes.patch`):**
  - Native `1×` MSAA single-tile render path (`SceneRenderer::InitRenderTargets` / `sub_82392F40`) with `2×` internal resolution (2560×1440) and `16×` anisotropic filtering (set `JRT_KEEP_MSAA=1` to restore original 4× MSAA tiling).
  - Integer-scaled texture fetches (`num_format = 1`), DXBC memexport signed rounding (`round_bias_temp`), exact constant-register dirty tracking across spanning `Type0` register writes, safe D3D12 stencil clear tracking, and standalone `Shift`/`Ctrl`/`Alt` keyboard bindings in `rexhid`.
- **Accurate Joy Ride Turbo Controls (Verified from `data/input/gamepad.lua`):**
  - **Accelerate (`RT`):** `W` / `Up`
  - **Brake / Reverse (`LT`):** `S` / `Down`
  - **Steer Left / Right & Air Spin (`L-Stick`):** `A`/`Left`, `D`/`Right`
  - **Drift (`X`):** `LShift` *(standalone `Shift`/`Ctrl`/`Alt` supported without interrupting steering!)*
  - **Boost / Menu Back (`B`):** `Space` / `Backspace`
  - **Use Item / Select (`A`):** `Enter` / `E`
  - **Look Behind (`Y` / `LB`):** `C` / `Q`
  - **Change Camera (`RB`):** `V`
  - **Reset Car (`Back`):** `R`
  - **Air Flips & Barrel Rolls (`R-Stick`):** `I` / `K` / `J` / `L`
  - **Horn (`RS Click`):** `H` · **Pause (`Start`):** `Escape`
  - Simultaneous Xbox / SDL3 controller support with full button/trigger remapping and automatic conflict swapping in the PC Builder.

## Building from Your Own Xbox 360 Dump
### Option A — Use the PC Builder (Recommended)
1. Download the latest `JoyRideTurboBuilder` release archive from **Releases** (or compile `builder/JoyRideTurboBuilder.cs` with `builder/build_builder.ps1`).
2. Install the prerequisites shown in the Builder's **Installed Requirements** tab:
   - Visual Studio 2022 (Desktop C++ + Clang)
   - CMake 3.25+ and Ninja
   - Patched [ReXGlue SDK](https://github.com/rexglue/rexglue-sdk) (`0.12.0+` with `patches/rexglue_gpu_fixes.patch` applied)
   - [360sona Native SDK](https://360sona.com) (free Windows x64 SDK, unpacked under `thirdparty/sona-sdk/`)
3. Launch `JoyRideTurboBuilder.exe`, select your legal Xbox 360 *Joy Ride Turbo* dump (`LIVE` STFS package or extracted `default.xex`), and click **Build PC Port**.

### Option B — Command Line
```powershell
# 1. Extract your legally dumped STFS (LIVE) package
rexglue vfs dump "<path-to-5841125E-LIVE-package>" ../extracted

# 2. Generate recompiled C++ code locally
rexglue codegen joy_ride_turbo_manifest.toml

# 3. Configure & build
cmake --preset win-amd64 `
  -DCMAKE_PREFIX_PATH="<path-to-rexglue-sdk>/win-amd64" `
  -DSONA_SDK_DIR="<path-to-360sona-native-sdk>"
cmake --build --preset win-amd64-release
```

## Credits & Attribution
- Static recompilation runtime: [**ReXGlue SDK**](https://github.com/rexglue/rexglue-sdk)
- Xbox 360 Avatars: **Powered by 360sona** — [https://360sona.com](https://360sona.com)
- *Joy Ride Turbo* is copyright © Microsoft Corporation / BigPark. This project is an independent, unofficial recompilation toolkit and is not affiliated with or endorsed by Microsoft, Xbox, BigPark, or 360sona.
