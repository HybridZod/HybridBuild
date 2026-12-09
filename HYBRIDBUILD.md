# HybridBuild

Custom Xbox Series → Windows D3D12 compatibility build and launcher for legally owned Xbox Series titles (no game files, code, or assets included).

## What's in HybridBuild
- **Hardware Auto-Detector (`HybridBuild-Launcher.exe`):** Reads true 64-bit DXGI VRAM, system RAM, GPU vendor/RTX status, and CPU thread count, automatically tuning 4 GB / 6 GB / 8 GB / 12 GB+ VRAM tiers, D3D12 Tier-2 tiled mip levels (`VICTORY_LEVELS_ON_DEMAND`), eviction thresholds, and worker thread counts.
- **Real Hardware DXR 1.1 Ray Tracing (`VICTORY_HW_RT=1`):** Lifts console BVH traversal to native SM 6.6 `RayQuery` with targeted per-resource BLAS/TLAS UAV barriers (ported from `LarpCity` `5b29228`).
- **One-Time BRDF / LUT / Decoration Protection (`LarpCity #335`):** Prevents black skin/bodies, crushed interiors, and broken specular reflections by compiling all 6 env BRDF / area-light / hair-phase LUT shaders synchronously.
- **Fixed-Function State Deduplication & Cached Depth-Bounds (`LarpCity #1557`):** Skips redundant viewport, scissor, blend-factor, stencil-ref, and depth-bounds calls and removes per-call COM `QueryInterface`.
- **Live Graphics Mod (`compose.rs` + `graphics-mod.txt`):** Live-reloading edge-preserving bilateral `denoise`, CAS `sharpen`, `highlight_tame`, `shadow_lift`, `contrast`, `vibrance`, and `exposure`.

## Credits & License
Licensed under **GPL-3.0-or-later** (see `LICENSE`). Built on:
- **VIctory** (Marvisak & contributors)
- **VIctory-NVIDIA** (trustno1-coder & contributors)
- **VIctory-Turing** (AirKyzzZ & contributors)
- **LarpCity / larp** (CNF, gamingwithhomie, larpcity & contributors) — `#335`, `5b29228`, `#1557`
- **larp-dilih** (RicerBoy & contributors) — native settings offsets reference
