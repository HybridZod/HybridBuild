# HybridBuild

![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue.svg)
![Platform: Windows x64](https://img.shields.io/badge/Platform-Windows%20x64-0078D6.svg)
![Engines: LarpCity v1.3.0 & Rust D3D12](https://img.shields.io/badge/Engine-LarpCity%20v1.3.0%20%7C%20Rust%20D3D12-orange.svg)

**HybridBuild** is an open-source Xbox Series X|S → Windows D3D12 compatibility layer and hardware-aware launcher for running legally owned Xbox Series titles on Windows PCs.

> **Disclaimer:** No game files, proprietary binaries, or copyrighted assets are included in this repository. Users must supply their own legally obtained Xbox Series title files and fetch official upscaler runtimes separately.

---

## Key Features

- **Hardware Auto-Tuner (`HybridBuild-Launcher.exe`)**
  Reads true 64-bit DXGI VRAM, GPU vendor / RTX capability, system RAM, and CPU thread count at startup and tunes streaming budgets, upscaler presets, and worker threads automatically.
- **LarpCity `v1.3.0` Fast Engine Integration**
  Detects a local `Larp` runtime directory, syncs `options.ini` (`stream_budget` & `frame_rate`) and `settings.ini` (`DLSS` / `FSR`, Reflex Boost, sharp textures, clean volumetrics & soft shadows), with a one-click fallback to the built-in Rust engine.
- **Hardware DXR 1.1 Ray Tracing (`VICTORY_HW_RT=1`)**
  Native SM 6.6 `RayQuery` with targeted per-resource BLAS/TLAS UAV barriers (ported from `LarpCity` `5b29228`).
- **One-Time BRDF / LUT Protection (`LarpCity #335`)**
  Synchronously compiles one-time environment BRDF, area-light, and hair-phase LUT shaders so lighting, characters, and reflections never break.
- **Fixed-Function State Deduplication (`LarpCity #1557`)**
  Eliminates redundant viewport, scissor, blend-factor, stencil-ref, and depth-bounds calls and removes per-call COM `QueryInterface`.
- **Live Graphics Post-Processing (`compose.rs` + `graphics-mod.txt`)**
  Live-reloading bilateral `denoise`, CAS `sharpen`, `highlight_tame`, `shadow_lift`, `contrast`, `vibrance`, and `exposure`.
- **HybridBuild Optimizer Addon (`addon/HybridBuild.asi`)**
  Native C++ Kerosene Addon (API 1.1) adding an in-game **HybridBuild Optimizer** menu: real-time FPS Boost presets (traffic & crowd density scaling), 1-click nearby clutter cleanup, Crisp Noon / Golden Hour / Clear Neon Night lighting presets, timecycle filter cleanup, live FPS/speedometer telemetry, and instant repair/heal.

---

## Automatic Hardware Tiers

| GPU VRAM Tier | Console Profile | Stream Budget | Default Upscaler | Texture Detail |
| :--- | :--- | :--- | :--- | :--- |
| **4 GB** | Series S | `2400 MB` | DLSS / FSR Balanced | 1 level down |
| **6 GB** | Series S | `3400 MB` | DLSS / FSR Quality | Full |
| **8 GB** | Series S | `3800 MB` | DLSS / FSR Quality | Full |
| **12 GB+** | Series X | `default` | DLSS / FSR Quality | Full |

---

## Quick Start

### 1. Build the Launcher (Windows — no extra SDK required)
Run `Build-HybridBuild-Launcher.cmd` (uses Windows' built-in .NET Framework `csc.exe`):
```cmd
Build-HybridBuild-Launcher.cmd
```
Launch `HybridBuild-Launcher.exe` and click **Browse** to select your Xbox title executable.

### 2. Build the Built-in Rust Engine (Optional Fallback)
Requires Rust (see `rust-toolchain.toml`) and MSVC Build Tools:
```powershell
cargo build --release --bin victory
```

### 3. Optional Upscaler Runtimes
Fetch official redistributables directly from the vendors:
- `Get-NVIDIA-DLSS.cmd` — NVIDIA DLSS & Frame Generation (RTX GPUs)
- `Get-AMD-FSR.cmd` — AMD FSR (AMD / Intel / non-RTX GPUs)

### In-Game Controls (LarpCity Engine)
- **`F9`** — Toggle live FPS, VRAM, and CPU overlay
- **`F10`** — Open live graphics, upscaler, and Frame Generation menu

---

## Project Structure

```text
HybridBuild/
├── launcher/                   # C# WinForms launcher + DXGI hardware auto-detector
├── crates/                     # Rust D3D12 compatibility layer & shader translator
├── apps/                       # Rust CLI / host entry points
├── Build-HybridBuild-Launcher.cmd
├── graphics-mod.txt            # Live-reloading post-processing parameters
├── Get-NVIDIA-DLSS.cmd         # Official NVIDIA DLSS fetcher
└── Get-AMD-FSR.cmd             # Official AMD FSR fetcher
```

---

## Contributing & Contact

Contributions, bug reports, hardware test logs, and optimization ideas are welcome!

- **Want to contribute code or test on new GPUs?**
  1. Fork the repository and create a feature branch (`git checkout -b feat/your-change`).
  2. Test your changes and ensure no copyrighted or personal files are included.
  3. Open a [Pull Request](https://github.com/HybridZod/HybridBuild/pulls) describing what changed and what hardware you tested on.
- **Have an idea, question, or want to collaborate?**
  - Open an [Issue](https://github.com/HybridZod/HybridBuild/issues/new) (use it for bug reports, feature requests, or to ask about contributing).
  - Reach out directly via GitHub: **[@HybridZod](https://github.com/HybridZod)**

---

## License & Upstream Credits

Licensed under **GPL-3.0-or-later** (see [LICENSE](LICENSE)). Built upon the open-source work of:
- **VIctory** (Marvisak & contributors)
- **VIctory-NVIDIA** (trustno1-coder & contributors)
- **VIctory-Turing** (AirKyzzZ & contributors)
- **LarpCity / larp** (CNF, gamingwithhomie, larpcity & contributors) — `#335`, `5b29228`, `#1557`
- **larp-dilih** (RicerBoy & contributors) — native settings reference
