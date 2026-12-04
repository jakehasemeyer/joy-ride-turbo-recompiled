# Joy Ride Turbo: Recompiled (PC Port)

An experimental native Windows x64 static recompilation port & PC Builder for **Joy Ride Turbo** (Xbox 360 XBLA, Title ID `5841125E`), powered by [**ReXGlue SDK**](https://github.com/rexglue/rexglue-sdk) and Xbox 360 Avatars [**Powered by 360sona**](https://360sona.com).

> **Legal Notice:** This repository contains **zero copyrighted Xbox 360 game dumps, ROMs, executables, or recompiled game code**. You must supply your own legally dumped Xbox 360 copy of *Joy Ride Turbo* (STFS `LIVE` package or extracted `default.xex` + game files) to build and run the native PC executable.

## Features
- **Interactive PC Builder GUI (`builder/JoyRideTurboBuilder.cs`):**
  - Guides you through selecting your legal Xbox 360 dump, checking **Installed Requirements**, configuring **Graphics & FPS** (30–240 FPS, resolution scale, Shadow Quality tiers, D3D12/Vulkan, FXAA, MSAA), customizing **Keyboard & Controller Controls**, previewing your **3D Xbox 360 Avatar** (interactive 360° orbit, Full Body / Bust, Wave / Idle), and compiling `joy_ride_turbo.exe` locally.
- **Xbox 360 Avatar Support ([Powered by 360sona](https://360sona.com)):**
  - Load any Xbox 360 Gamertag's live avatar or roll a random plain-clothes driver with zero Xbox 360 NAND system files required.
  - Full 71-joint skeleton alignment, packed `HEND3N` (`10_11_11`) vertex normals, and 3D preview inside the PC Builder.
- **Native Xbox 360 Achievement Toasts:**
  - Custom ImGui Xbox 360-style achievement notification overlay with unlock sound and trophy/orb artwork.
- **120–240 FPS Native Timing & Physics (1440p default, 4K-ready):**
  - Default **120 FPS** (`--gpu.frame_limit=120.0`), configurable to **30 / 60 / 120 / 144 / 165 / 240 FPS** or uncapped (`0`), with automatic desktop refresh rate detection.
  - Dynamic startup patching of all 22 guest `.rdata` fixed-timestep constants (`1/30` → `1/target_fps`).
  - `PhysicsWorld::Step` (`sub_826F8EF0`) substepper & Havok `hkpSolverInfo::m_tau` scaling so kart physics and collisions stay at exact `1.00×` Xbox 360 speed from 30 to 240 FPS.
  - Windows high-resolution waitable timer + `_mm_pause()` host frame pacer in `D3DDevice_Swap` (`sub_825D2E58`) holding **±0.15 ms** frametime consistency at 120 FPS.
- **PC Graphics Enhancements, Shadow Tiers & Deep ReXGlue GPU Optimizations (`patches/rexglue_gpu_fixes.patch`):**
  - Native `1×` MSAA single-tile render path (`SceneRenderer::InitRenderTargets` / `sub_82392F40`) with `2×` (1440p) / `3×` (4K) internal resolution and `16×` anisotropic filtering (set `JRT_KEEP_MSAA=1` to restore original 4× MSAA tiling).
  - Engine-level **Shadow Quality** tiers (`ultra` / `high` / `medium` / `low`) with scale-aware 4K host sizing (`2304²×3` on High, `3072²×3` on Ultra) so 4K avoids wasteful `4032²×3` shadow overscaling and EDRAM tile spills.
  - Direct Host RT → Texture resolve (color, bloom, depth/shadow arrays, and zero-shader RB-swapped frontbuffer), persistent shared memory page state, unclipped clear-quad EDRAM cutout, pipelined async occlusion queries, hazard-aware MemExport skinning barriers, DXBC pixel shader refactoring, direct D3D12 command-list recording, lock-free `TextureCache` fast paths, and `x86-64-v3` (AVX2 + FMA) codegen.
  - Integer-scaled texture fetches (`num_format = 1`), DXBC memexport signed rounding (`round_bias_temp`), exact constant-register dirty tracking, clean shutdown lifecycle fixes (`rexxam.dll`), and standalone `Shift`/`Ctrl`/`Alt` keyboard bindings in `rexhid`.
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

## Performance & Benchmarks

### Test System
All measurements below were captured on a single Windows PC using an automated boot → garage → active 8-car race driving run (`JRT_AUTOTEST=1`, `JRT_AUTOTEST_RACE=1`, `JRT_AUTOTEST_DRIVE=1`, uncapped `JRT_UNLOCK_SYNC=1`, Release `x86-64-v3` AVX2+FMA build, `16×` AF, FXAA Extreme enabled):

| Component | Specification |
| :--- | :--- |
| **CPU** | Intel Core i7-11700K @ 3.60 GHz (8C / 16T, AVX2 + FMA) |
| **GPU** | NVIDIA GeForce RTX 5070 Ti (Driver `617.14`) |
| **RAM** | 32 GB DDR4 |
| **OS** | Windows 11 Pro (Build 26200) |

### Uncapped Performance Benchmarks

| Configuration | Resolution | Shadows | Garage (26–31s) | In-Race (54–72s) | Overall Avg | Speedup / Gain |
| :--- | :--- | :--- | ---: | ---: | ---: | ---: |
| **Initial Port Baseline (Pre-Opt)** | 4K (`3×3`, `3840×2160`) | Ultra (`4032²×3`) | 98.5 FPS *(10.15 ms)* | **57.4 FPS** *(17.43 ms)* | — | — |
| **Optimized — D3D12 4K High** *(Default)* | 4K (`3×3`, `3840×2160`) | High (`2304²×3`) | **266.7 FPS** *(3.75 ms)* | **138.4–148.6 FPS** *(6.73–7.23 ms)* | **198.4 FPS** | **+141% to +159% (`2.4×–2.6×`)** vs. baseline |
| **Optimized — D3D12 1440p High** | 1440p (`2×2`, `2560×1440`) | High (`2048²×3`) | **298.4 FPS** *(3.35 ms)* | **183.3–199.3 FPS** *(5.02–5.46 ms)* | **218.4 FPS** | **+67% to +82%** vs. Round 1 1440p *(109.5 FPS)* |
| **Optimized — D3D12 720p High** | 720p (`1×1`, `1280×720`) | High (`1024²×3`) | **~300 FPS** *(p50 3.33 ms)* | **204.3 FPS** *(4.89 ms)* | **209.9 FPS** | **+33.4%** vs. Round 1 720p *(153.2 FPS)* |
| **Optimized — Vulkan 4K High** | 4K (`3×3`, `3840×2160`) | High (`2304²×3`) | **128.6 FPS** *(7.77 ms)* | **80.1 FPS** *(12.49 ms)* | **140.8 FPS** | **+94.9%** vs. Round 1 Vulkan *(41.1 FPS)* |

### Locked 120 FPS Frame Pacing
Measured in paced mode (`--gpu.frame_limit=120.0`) with the high-resolution waitable timer pacer:
- **Median (`p50`):** `8.333 ms` (exact `120.00 FPS` lock)
- **5th–95th percentile (`p05`–`p95`):** `8.181 ms` – `8.485 ms` (**±0.15 ms** jitter across 90% of frames)
- **99th percentile (`p99`):** `8.683 ms`

### Performance Advantages Over Regular Xbox 360 Emulators
Compared to running *Joy Ride Turbo* on original Xbox 360 hardware (720p / 30 FPS) or standard Xbox 360 emulators (such as stock Xenia / Xenia Canary):

1. **4.6×–6.5× Higher In-Race Framerate With Accurate `1.00×` Physics:**
   - Standard Xbox 360 emulators run *Joy Ride Turbo* locked at its original **30 FPS** cap; forcing higher framerates via emulator VSync overrides causes sped-up gameplay or unstable Havok kart physics.
   - This port dynamically patches all 22 fixed-timestep constants and substeps Havok physics natively, sustaining **138–149 FPS at native 4K** and **183–199 FPS at 1440p** in full 8-car races with accurate handling and collisions.
2. **Ahead-of-Time Native x86-64 (`x86-64-v3` AVX2+FMA) vs. Runtime PowerPC JIT:**
   - Every PowerPC function in `default.xex` is statically compiled ahead of time by Clang (`-O3 -march=x86-64-v3`), eliminating runtime JIT compilation stutters, code-cache misses, and emulator block-dispatch overhead (sustaining a **204+ FPS** in-race / **~300 FPS** garage CPU ceiling).
3. **2.4×–2.6× Faster 4K GPU Throughput Than Stock Xenos Emulation:**
   - Hardware GPU timestamp profiling (`JRT_GPU_PROFILE=1`) showed that stock Xenos RTV emulation spent **>70% of 4K GPU time on emulation overhead** (`7.1 ms` in EDRAM ownership transfers/clears + `3.5 ms` in 3-pass `DumpRT → ResolveCopy → TextureLoad` round-trips).
   - Our custom D3D12 optimizations slash those bottlenecks directly:
     - **EDRAM Transfers & Clears:** `7.11 ms` → `0.69 ms` (**-90%**) via CPU-evaluated unclipped clear-quad bounds, depth/stencil clear-quad cutouts, and stencil-flag fixes.
     - **Render-Target Dumps (`DumpRT`):** `1.03 ms (14/frame)` → `0.024 ms (1/frame)` (**-98%**) via direct Host RT → Texture copies for color, bloom, depth/shadow arrays, and zero-shader RB-swapped frontbuffer resolves.
     - **Texture Loads (`TextureLoad`):** `1.81 ms (30/frame)` → `0.157 ms (14/frame)` (**-91%**).
     - **D3D12 Command Replay (`DCL_exec`):** `3.23 ms` → `0.255 ms` (**-92%**) via direct `ID3D12GraphicsCommandList` recording with automatic async-PSO fallback.
     - **Texture Binding CPU (`RequestTextures`):** `1.8–2.8 ms` → `0.72–0.93 ms` (**3× faster**) via lock-free L2 scaled-resolve checks, cached-layout lookups, surgical invalidation, and inline SRV descriptor caching.
     - **Shader & Barrier Efficiency:** Pipelined async occlusion queries (eliminating 2×/frame GPU stalls), hazard-aware MemExport barriers, persistent shared memory page tracking, and DXBC pixel shader refactoring (`kGlobalFlagRefactoringAllowed`).

## Building from Your Own Xbox 360 Dump
### Option A: Use the PC Builder (Recommended)
1. Download the standalone `JoyRideTurboBuilder.exe` from **Releases** (or compile `builder/JoyRideTurboBuilder.cs` with `builder/build_builder.ps1`).
2. Install the prerequisites shown in the Builder's **Installed Requirements** tab:
   - Visual Studio 2022 (Desktop C++ + Clang)
   - CMake 3.25+ and Ninja
   - Patched [ReXGlue SDK](https://github.com/rexglue/rexglue-sdk) (`0.12.0+` with `patches/rexglue_gpu_fixes.patch` applied)
   - [360sona Native SDK](https://360sona.com) (free Windows x64 SDK, unpacked under `thirdparty/sona-sdk/`)
3. Launch `JoyRideTurboBuilder.exe`, select your legal Xbox 360 *Joy Ride Turbo* dump (`LIVE` STFS package or extracted `default.xex`), and click **Build PC Port**.

### Option B: Command Line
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
- Xbox 360 Avatars: **Powered by 360sona** ([https://360sona.com](https://360sona.com))
- *Joy Ride Turbo* is copyright © Microsoft Corporation / BigPark. This project is an independent, unofficial recompilation toolkit and is not affiliated with or endorsed by Microsoft, Xbox, BigPark, or 360sona.
