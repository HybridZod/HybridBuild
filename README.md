# HybridBuild

**HybridBuild** is an open-source Xbox Series X|S → Windows D3D12 compatibility layer and hardware-aware launcher for running legally owned Xbox Series titles on Windows PCs.

> **No game files, proprietary code, or copyrighted assets are included in this repository.** You must supply your own legally obtained Xbox Series title files and official NVIDIA DLSS / AMD FSR runtime libraries (`Get-NVIDIA-DLSS.cmd`, `Get-AMD-FSR.cmd`).

## Highlights
- **Hardware Auto-Tuner (`HybridBuild-Launcher.exe`)** — Automatically detects true 64-bit DXGI VRAM, GPU vendor / RTX support, system RAM, and CPU thread count, tuning 4 GB / 6 GB / 8 GB / 12 GB+ VRAM profiles with zero manual config editing.
- **Fast Engine Integration (LarpCity `v1.3.0`)** — Automatically detects a local `Larp` runtime folder, syncs `options.ini` (`stream_budget` by VRAM tier, `frame_rate = 60`) and `settings.ini` (`DLSS` / `FSR` Quality, Reflex Boost, clean volumetrics & soft shadows, `rt_directional_shadows = medium`, motion blur off, crisp texture mip bias), with one-click fallback to the built-in Rust engine.
- **Hardware DXR 1.1 Ray Tracing (`VICTORY_HW_RT=1`)** — Native SM 6.6 `RayQuery` with targeted per-resource BLAS/TLAS UAV barriers (ported from `LarpCity` `5b29228`).
- **One-Time BRDF / LUT / Decoration Protection (`LarpCity #335`)** — Synchronously compiles one-time environment BRDF, area-light, and hair-phase LUT pixel shaders so lighting, characters, and specular reflections render cleanly.
- **Fixed-Function State Deduplication & Cached Depth-Bounds (`LarpCity #1557`)** — Eliminates redundant viewport/scissor/blend/stencil/depth-bounds calls and removes per-call COM `QueryInterface`.
- **Live Graphics Post-Processing (`compose.rs` + `graphics-mod.txt`)** — Live-reloading edge-preserving bilateral `denoise`, CAS `sharpen`, `highlight_tame`, `shadow_lift`, `contrast`, `vibrance`, and `exposure`.

## Quick Start

### 1. Build the Launcher (Windows, no extra SDK needed)
Run `Build-HybridBuild-Launcher.cmd` (uses Windows' built-in .NET Framework `csc.exe`):
```cmd
Build-HybridBuild-Launcher.cmd
```
This produces `HybridBuild-Launcher.exe`. On first run, click **Browse** to select your Xbox title executable.

### 2. Build the Rust Compatibility Engine (Optional Fallback)
Requires Rust (see `rust-toolchain.toml`) and MSVC Build Tools:
```powershell
cargo build --release --bin victory
```

### 3. Optional Upscaler Runtimes
Fetch official redistributables directly from NVIDIA / AMD:
- `Get-NVIDIA-DLSS.cmd` (for NVIDIA RTX DLSS / Frame Generation)
- `Get-AMD-FSR.cmd` (for AMD / non-RTX FSR)

## License & Upstream Credits
Licensed under **GPL-3.0-or-later** (see [LICENSE](LICENSE)). Built upon the work of:
- **VIctory** (Marvisak & contributors)
- **VIctory-NVIDIA** (trustno1-coder & contributors)
- **VIctory-Turing** (AirKyzzZ & contributors)
- **LarpCity / larp** (CNF, gamingwithhomie, larpcity & contributors) — `#335`, `5b29228`, `#1557`
- **larp-dilih** (RicerBoy & contributors) — native settings reference
