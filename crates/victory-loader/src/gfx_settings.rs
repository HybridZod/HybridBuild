//! Native GTA VI graphics quality hook (ported from RicerBoy/DropItLikeItsHot
//! `larp-dilih` v1.2.2 `crates/larp-game/src/settings.rs` and `hooks.rs`).
//!
//! Hooks `frame_settings_mgr_apply(manager, settings, flag)` at RVA `0x1D7_0C40`
//! (retail 1.0.2.1 `b99f876b`) and adjusts fields inside the `0x6F8`-byte
//! settings block (`rdx`) before the title commits it.
//!
//! Controlled by `VICTORY_GFX_PRESET`:
//! - unset / `off`: disabled (title defaults).
//! - `rt-low`: RT Low (sun shadows Medium to avoid blocky tiles, local lamp RT
//!   shadows Low, distant-light RT shadows Off, BVH quality Low, soft shadows Low).
//! - `perf`: `rt-low` plus low-GPU cuts (volumetrics Low, grass/long/particle
//!   shadows Low/Off, tree & water tessellation Low/Off, SSRO 1 sample, VRS On).

use std::sync::atomic::{AtomicU8, Ordering};

use crate::callhook::{Regs, hook_entry};

/// `frame_settings_mgr_apply(manager, settings, flag)` in retail 1.0.2.1.
const APPLY_RVA: usize = 0x1D7_0C40;
/// `push r15; push r14; push r13; push r12; push rsi; push rdi; push rbp; push rbx`
const APPLY_PROLOGUE: &[u8] = &[0x41, 0x57, 0x41, 0x56, 0x41, 0x55, 0x41, 0x54, 0x56, 0x57, 0x55, 0x53];

const MODE_OFF: u8 = 0;
const MODE_RT_LOW: u8 = 1;
const MODE_PERF: u8 = 2;

static MODE: AtomicU8 = AtomicU8::new(MODE_OFF);

#[inline]
unsafe fn set_i32(block: *mut u8, offset: usize, val: i32) {
    // SAFETY: caller ensures `block` points to the 0x6F8-byte settings block.
    unsafe { block.add(offset).cast::<i32>().write_unaligned(val) };
}

#[inline]
unsafe fn set_bool(block: *mut u8, offset: usize, val: bool) {
    // SAFETY: caller ensures `block` points to the 0x6F8-byte settings block.
    unsafe { block.add(offset).write(u8::from(val)) };
}

unsafe extern "C" fn on_apply(regs: *mut Regs) {
    let mode = MODE.load(Ordering::Relaxed);
    if mode == MODE_OFF {
        return;
    }
    // `rdx` is the second parameter: `*mut u8` to the 0x6F8-byte settings block.
    // SAFETY: `regs` is our thunk's saved register frame.
    let block = unsafe { (*regs).rdx as *mut u8 };
    if block.is_null() {
        return;
    }
    // SAFETY: `frame_settings_mgr_apply` always receives a valid 0x6F8-byte settings block.
    unsafe {
        // --- Ray Tracing Low (larp-dilih 1.2.2) ---
        // Sun RT shadows stay Medium (1): Low (0) brings back blocky shadow tiles.
        set_i32(block, 0x588, 1); // rt_directional_shadows = Medium
        set_i32(block, 0x58c, 0); // rt_local_shadows = Low
        set_bool(block, 0x590, false); // rt_lod_light_shadows = Off
        set_i32(block, 0x4f8, 0); // bvh_quality = Low
        // Soft shadows Low (0) prevents 16x16 blocky shadow tiles and saves GPU.
        set_i32(block, 0x5ac, 0); // shadow_soft_shadows = Low

        if mode >= MODE_PERF {
            // --- High-Performance GPU Cuts (keeps real RT lighting & reflections) ---
            set_i32(block, 0x4d8, 0); // volumetrics_quality = Low
            set_i32(block, 0x5e0, 0); // volumetrics_lighting_quality = Low
            set_bool(block, 0x5e8, false); // volumetrics_raymarch_resolution_unclamped = Off
            set_i32(block, 0x5a4, 0); // shadow_grass_shadows = Low
            set_bool(block, 0x5a8, false); // shadow_long_shadows = Off
            set_bool(block, 0x5a9, false); // shadow_particle_shadows = Off
            set_i32(block, 0x4d0, 0); // tessellation = Low
            set_bool(block, 0x5cc, false); // tree_tessellation_enabled = Off
            set_i32(block, 0x60c, 0); // water_tessellation_quality = Low
            set_i32(block, 0x5b8, 1); // ssro_sample_count = 1
            set_i32(block, 0x568, 2); // lens_flares_screen_res_div_exponent = 2 (1/4 res)
            set_bool(block, 0x619, true); // vrs_enabled = On (hardware VRS)
        }
    }
    static ONCE: std::sync::Once = std::sync::Once::new();
    ONCE.call_once(|| {
        let name = if mode >= MODE_PERF { "perf" } else { "rt-low" };
        tracing::info!(preset = name, "gfx_settings: applied native GPU performance overrides to title settings block");
    });
}

/// Installs the native graphics-settings hook if `VICTORY_GFX_PRESET` is set
/// (`rt-low` or `perf`).
///
/// # Safety
/// `base..base + size` is the mapped title executable and no title thread runs yet.
pub unsafe fn install(base: usize, size: usize) {
    let Ok(raw) = std::env::var("VICTORY_GFX_PRESET") else {
        return;
    };
    let mode = match raw.trim().to_ascii_lowercase().as_str() {
        "" | "0" | "off" => return,
        "rt-low" | "rtlow" => MODE_RT_LOW,
        "perf" | "low" | "1" | "on" => MODE_PERF,
        other => {
            tracing::warn!(preset = other, "gfx_settings: unknown VICTORY_GFX_PRESET (use rt-low or perf)");
            return;
        }
    };
    if APPLY_RVA + APPLY_PROLOGUE.len() > size {
        tracing::warn!("gfx_settings: image too small for frame_settings_mgr_apply hook");
        return;
    }
    MODE.store(mode, Ordering::Relaxed);
    // SAFETY: caller guarantees `base + APPLY_RVA` is mapped title code and no title thread runs yet.
    match unsafe { hook_entry(base + APPLY_RVA, APPLY_PROLOGUE, on_apply) } {
        Ok(()) => {
            tracing::info!(
                preset = raw.trim(),
                rva = format_args!("{APPLY_RVA:#x}"),
                "gfx_settings: hooked frame_settings_mgr_apply (RT Low + GPU perf)"
            );
        }
        Err(e) => {
            MODE.store(MODE_OFF, Ordering::Relaxed);
            tracing::warn!(error = %e, "gfx_settings: skipped hook (build mismatch)");
        }
    }
}
