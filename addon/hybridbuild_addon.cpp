// HybridBuild Optimizer Addon v1.1.0 for Kerosene (Addon API 1.1)
// Smart Auto-FPS adaptive density, traffic/crowd scaling, clutter cleanup,
// crisp lighting/weather presets, vehicle mods, and player/mission helpers.
// Uses 100% verified ViceHook natives (zero hardcoded memory offsets).
// Licensed under GPL-3.0-or-later.

#include "kerosene_addon.h"
#include "natives.h"

#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>

namespace {

const KeroseneApiV1* g_api = nullptr;

// FPS Boost state
// 0 = Off (Custom Sliders), 1 = Balanced (60%), 2 = High FPS (35%), 3 = Ultra FPS (15%), 4 = Empty World (0%)
int32_t g_fpsPreset = 0;
int32_t g_trafficPct = 100;
int32_t g_crowdPct = 100;
bool g_autoFps = false;
float g_adaptiveScale = 1.0f;

// Graphics / World state
bool g_lockClearWeather = false;
bool g_freezeWeather = false;
bool g_freezeTime = false;
int32_t g_hourSlider = 12;
int32_t g_timeScaleIdx = 0; // 0=1.0, 1=0.75, 2=0.5, 3=0.25

// Vehicle & Player state
bool g_autoRepair = false;
bool g_seatbelt = false;
bool g_godMode = false;
bool g_neverWanted = false;
bool g_infStamina = false;
int32_t g_runSpeedIdx = 0; // 0=1.0, 1=1.35, 2=1.75, 3=2.2

// Live telemetry & timers
float g_smoothFps = 0.0f;
float g_smoothMs = 0.0f;
float g_speedKmh = 0.0f;
double g_weatherTimer = 0.0;
double g_repairTimer = 0.0;

uint32_t joaat(const char* s) {
    uint32_t hash = 0;
    for (; *s; ++s) {
        char c = *s;
        if (c >= 'A' && c <= 'Z') c = static_cast<char>(c - 'A' + 'a');
        hash += static_cast<uint8_t>(c);
        hash += (hash << 10);
        hash ^= (hash >> 6);
    }
    hash += (hash << 3);
    hash ^= (hash >> 11);
    hash += (hash << 15);
    return hash;
}

float baseTrafficScale() {
    switch (g_fpsPreset) {
        case 1: return 0.60f;
        case 2: return 0.35f;
        case 3: return 0.15f;
        case 4: return 0.00f;
        default: return static_cast<float>(g_trafficPct) / 100.0f;
    }
}

float baseCrowdScale() {
    switch (g_fpsPreset) {
        case 1: return 0.60f;
        case 2: return 0.35f;
        case 3: return 0.15f;
        case 4: return 0.00f;
        default: return static_cast<float>(g_crowdPct) / 100.0f;
    }
}

float activeTrafficScale() {
    float b = baseTrafficScale();
    return g_autoFps ? (b * g_adaptiveScale) : b;
}

float activeCrowdScale() {
    float b = baseCrowdScale();
    return g_autoFps ? (b * g_adaptiveScale) : b;
}

void applyWeatherNow(const char* name, bool freeze) {
    Hash h = joaat(name);
    MISC::SET_WEATHER_TYPE(h, TRUE, TRUE, FALSE, 0.0f, FALSE, FALSE);
    MISC::_SET_WEATHER_TYPE_FROZEN(freeze ? TRUE : FALSE);
}

void notify(const char* msg) {
    if (g_api) g_api->notify(g_api->context, msg);
}

// --- FPS & World Callbacks ---

void onAutoFps(void*, int32_t v) {
    g_autoFps = (v != 0);
    g_adaptiveScale = 1.0f;
    notify(g_autoFps ? "HybridBuild: Auto-FPS Adaptive Density ON" : "HybridBuild: Auto-FPS Adaptive Density OFF");
}

void onFpsPreset(void*, int32_t v) {
    g_fpsPreset = v;
    if (v == 0) notify("HybridBuild: FPS Preset Off (custom sliders)");
    else if (v == 1) notify("HybridBuild: Balanced FPS (60%)");
    else if (v == 2) notify("HybridBuild: High FPS (35%)");
    else if (v == 3) notify("HybridBuild: Ultra FPS (15%)");
    else if (v == 4) notify("HybridBuild: Empty World (0%)");
}

void onTrafficPct(void*, int32_t v) { g_trafficPct = v; }
void onCrowdPct(void*, int32_t v) { g_crowdPct = v; }

void onClearClutter(void*) {
    Ped ped = PLAYER::PLAYER_PED_ID();
    if (!ped.valid()) return;
    Vector3 pos = ENTITY::GET_ENTITY_COORDS(ped, TRUE);
    MISC::CLEAR_AREA(pos, 140.0f, 0);
    notify("HybridBuild: Cleared nearby vehicles & clutter");
}

// --- Graphics & Lighting Callbacks ---

void onLockClearWeather(void*, int32_t v) {
    g_lockClearWeather = (v != 0);
    if (g_lockClearWeather) {
        applyWeatherNow("SUNNY", true);
        GRAPHICS::CLEAR_TIMECYCLE_MODIFIER();
        notify("HybridBuild: Crisp Sunny Weather Locked");
    } else {
        MISC::_SET_WEATHER_TYPE_FROZEN(g_freezeWeather ? TRUE : FALSE);
        notify("HybridBuild: Weather Unlocked");
    }
}

void onFreezeWeather(void*, int32_t v) {
    g_freezeWeather = (v != 0);
    MISC::_SET_WEATHER_TYPE_FROZEN((g_freezeWeather || g_lockClearWeather) ? TRUE : FALSE);
}

void onFreezeTime(void*, int32_t v) {
    g_freezeTime = (v != 0);
    CLOCK::PAUSE_CLOCK(g_freezeTime ? TRUE : FALSE, FALSE);
}

void onHourSlider(void*, int32_t v) {
    g_hourSlider = v;
    CLOCK::SET_CLOCK_TIME(g_hourSlider, 0, 0, TRUE);
}

void onTimeScale(void*, int32_t v) {
    g_timeScaleIdx = v;
    const float scales[] = {1.0f, 0.75f, 0.50f, 0.25f};
    int idx = (v >= 0 && v < 4) ? v : 0;
    MISC::SET_TIME_SCALE(scales[idx]);
}

void onPresetNoon(void*) {
    applyWeatherNow("SUNNY", true);
    CLOCK::SET_CLOCK_TIME(12, 0, 0, TRUE);
    GRAPHICS::CLEAR_TIMECYCLE_MODIFIER();
    notify("HybridBuild: Crisp Noon applied (Max FPS + Clarity)");
}

void onPresetGolden(void*) {
    applyWeatherNow("SUNNY", true);
    CLOCK::SET_CLOCK_TIME(17, 30, 0, TRUE);
    GRAPHICS::CLEAR_TIMECYCLE_MODIFIER();
    notify("HybridBuild: Golden Hour lighting applied");
}

void onPresetNeonNight(void*) {
    applyWeatherNow("CLEAR", true);
    CLOCK::SET_CLOCK_TIME(22, 30, 0, TRUE);
    GRAPHICS::CLEAR_TIMECYCLE_MODIFIER();
    notify("HybridBuild: Clear Neon Night applied");
}

void onClearTimecycle(void*) {
    GRAPHICS::CLEAR_TIMECYCLE_MODIFIER();
    notify("HybridBuild: Cleared timecycle post-process filter");
}

// --- Vehicle Callbacks ---

void onTurboBoost(void*) {
    Ped ped = PLAYER::PLAYER_PED_ID();
    if (!ped.valid()) return;
    Entity veh = PED::GET_VEHICLE_PED_IS_USING(ped, FALSE);
    if (!veh.valid()) { notify("HybridBuild: Enter a vehicle first"); return; }
    float cur = ENTITY::GET_ENTITY_SPEED(veh);
    float target = cur + 28.0f;
    if (target < 38.0f) target = 38.0f;
    if (target > 95.0f) target = 95.0f;
    VEHICLE::SET_VEHICLE_FORWARD_SPEED(veh, target, FALSE);
    notify("HybridBuild: Turbo Boost!");
}

void onAutoRepair(void*, int32_t v) { g_autoRepair = (v != 0); }

void onSeatbelt(void*, int32_t v) {
    g_seatbelt = (v != 0);
    Ped ped = PLAYER::PLAYER_PED_ID();
    if (ped.valid()) PED::SET_PED_CAN_BE_KNOCKED_OFF_VEHICLE(ped, g_seatbelt ? 1 : 0);
}

void onRepairVehicle(void*) {
    Ped ped = PLAYER::PLAYER_PED_ID();
    if (!ped.valid()) return;
    Entity veh = PED::GET_VEHICLE_PED_IS_USING(ped, FALSE);
    if (!veh.valid()) { notify("HybridBuild: Enter a vehicle first"); return; }
    VEHICLE::SET_VEHICLE_FIXED(veh);
    VEHICLE::SET_VEHICLE_DIRT_LEVEL(veh, 0.0f);
    notify("HybridBuild: Vehicle repaired & washed");
}

void onFlipVehicle(void*) {
    Ped ped = PLAYER::PLAYER_PED_ID();
    if (!ped.valid()) return;
    Entity veh = PED::GET_VEHICLE_PED_IS_USING(ped, FALSE);
    if (!veh.valid()) { notify("HybridBuild: Enter a vehicle first"); return; }
    VEHICLE::SET_VEHICLE_ON_GROUND_PROPERLY(veh, TRUE, 0, FALSE);
    notify("HybridBuild: Vehicle flipped upright");
}

// --- Player & Mission Callbacks ---

void onGodMode(void*, int32_t v) {
    g_godMode = (v != 0);
    Ped ped = PLAYER::PLAYER_PED_ID();
    if (ped.valid()) ENTITY::SET_ENTITY_INVINCIBLE(ped, g_godMode ? TRUE : FALSE);
}

void onNeverWanted(void*, int32_t v) {
    g_neverWanted = (v != 0);
    if (g_neverWanted) {
        PLAYER::SET_MAX_WANTED_LEVEL(0);
        Ped ped = PLAYER::PLAYER_PED_ID();
        if (ped.valid()) PLAYER::CLEAR_PLAYER_WANTED_LEVEL(ped);
    } else {
        PLAYER::SET_MAX_WANTED_LEVEL(5);
    }
}

void onRunSpeed(void*, int32_t v) { g_runSpeedIdx = v; }
void onInfStamina(void*, int32_t v) { g_infStamina = (v != 0); }

void onFullHeal(void*) {
    Ped ped = PLAYER::PLAYER_PED_ID();
    if (!ped.valid()) return;
    int maxHp = ENTITY::GET_ENTITY_MAX_HEALTH(ped, FALSE);
    if (maxHp <= 0) maxHp = 200;
    ENTITY::SET_ENTITY_HEALTH(ped, maxHp, ped, FALSE, FALSE);
    PED::_RESTORE_PED_STAMINA(ped, 100.0f);
    notify("HybridBuild: Health & Stamina restored");
}

void onInstantWasted(void*) {
    Ped ped = PLAYER::PLAYER_PED_ID();
    if (!ped.valid()) return;
    g_godMode = false;
    ENTITY::SET_ENTITY_INVINCIBLE(ped, FALSE);
    ENTITY::SET_ENTITY_HEALTH(ped, 0, ped, FALSE, FALSE);
    notify("HybridBuild: Mission Fail triggered (do 3x for Skip)");
}

// --- Info Readouts ---

void onFpsReadout(void*, char* out, uint32_t cap) {
    if (g_smoothFps > 0.1f)
        std::snprintf(out, cap, "%.1f FPS (%.1f ms)", g_smoothFps, g_smoothMs);
    else
        std::snprintf(out, cap, "Measuring...");
}

void onDensityReadout(void*, char* out, uint32_t cap) {
    std::snprintf(out, cap, "Traffic %.0f%% | Crowds %.0f%%%s",
        activeTrafficScale() * 100.0f, activeCrowdScale() * 100.0f,
        g_autoFps ? " [Auto]" : "");
}

void onSpeedReadout(void*, char* out, uint32_t cap) {
    float mph = g_speedKmh * 0.621371f;
    std::snprintf(out, cap, "%.0f km/h (%.0f mph)", g_speedKmh, mph);
}

// --- Per-Frame Tick ---

void onTick(void*, double dt) {
    // 1. Live FPS & adaptive density
    float ft = MISC::GET_FRAME_TIME();
    if (ft > 0.0005f && ft < 1.0f) {
        float instMs = ft * 1000.0f;
        float instFps = 1.0f / ft;
        if (g_smoothFps <= 0.1f) {
            g_smoothFps = instFps;
            g_smoothMs = instMs;
        } else {
            g_smoothFps = g_smoothFps * 0.90f + instFps * 0.10f;
            g_smoothMs = g_smoothMs * 0.90f + instMs * 0.10f;
        }
        if (g_autoFps) {
            if (g_smoothFps < 28.0f) {
                g_adaptiveScale -= static_cast<float>(dt) * 0.25f;
                if (g_adaptiveScale < 0.20f) g_adaptiveScale = 0.20f;
            } else if (g_smoothFps > 34.0f) {
                g_adaptiveScale += static_cast<float>(dt) * 0.12f;
                if (g_adaptiveScale > 1.0f) g_adaptiveScale = 1.0f;
            }
        }
    }

    // 2. Apply density multipliers every frame when < 100%
    float tScale = activeTrafficScale();
    float cScale = activeCrowdScale();
    if (tScale < 0.999f) {
        VEHICLE::SET_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME(tScale);
        VEHICLE::SET_RANDOM_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME(tScale);
        VEHICLE::SET_PARKED_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME(tScale);
    }
    if (cScale < 0.999f) {
        PED::SET_PED_DENSITY_MULTIPLIER_THIS_FRAME(cScale);
        PED::SET_SCENARIO_PED_DENSITY_MULTIPLIER_THIS_FRAME(cScale);
        PED::_SET_AMBIENT_PED_DENSITY_MULTIPLIER_THIS_FRAME(cScale);
    }

    // 3. Weather lock reinforcement
    if (g_lockClearWeather) {
        g_weatherTimer += dt;
        if (g_weatherTimer >= 5.0) {
            g_weatherTimer = 0.0;
            MISC::_SET_WEATHER_TYPE_FROZEN(TRUE);
        }
    }

    // 4. Player & Vehicle continuous effects
    Ped ped = PLAYER::PLAYER_PED_ID();
    if (ped.valid()) {
        if (g_godMode) ENTITY::SET_ENTITY_INVINCIBLE(ped, TRUE);
        if (g_neverWanted) {
            PLAYER::SET_MAX_WANTED_LEVEL(0);
            PLAYER::CLEAR_PLAYER_WANTED_LEVEL(ped);
        }
        if (g_infStamina) PED::_RESTORE_PED_STAMINA(ped, 100.0f);
        if (g_runSpeedIdx > 0) {
            const float rates[] = {1.0f, 1.35f, 1.75f, 2.20f};
            int idx = (g_runSpeedIdx < 4) ? g_runSpeedIdx : 0;
            PED::SET_PED_MOVE_RATE_OVERRIDE(ped, rates[idx]);
        }
        if (g_seatbelt) PED::SET_PED_CAN_BE_KNOCKED_OFF_VEHICLE(ped, 1);

        Entity veh = PED::GET_VEHICLE_PED_IS_USING(ped, FALSE);
        Entity target = veh.valid() ? veh : ped;
        g_speedKmh = ENTITY::GET_ENTITY_SPEED(target) * 3.6f;

        if (g_autoRepair && veh.valid()) {
            g_repairTimer += dt;
            if (g_repairTimer >= 1.0) {
                g_repairTimer = 0.0;
                VEHICLE::SET_VEHICLE_FIXED(veh);
                VEHICLE::SET_VEHICLE_DIRT_LEVEL(veh, 0.0f);
            }
        }
    }
}

void onEvent(void*, const KeroEventV1* e) {
    if (e && e->type == KEROSENE_EVENT_EFFECTS_OFF) {
        g_fpsPreset = 0;
        g_trafficPct = 100;
        g_crowdPct = 100;
        g_autoFps = false;
        g_adaptiveScale = 1.0f;
        g_lockClearWeather = false;
        g_freezeWeather = false;
        g_freezeTime = false;
        g_timeScaleIdx = 0;
        g_autoRepair = false;
        g_seatbelt = false;
        g_godMode = false;
        g_neverWanted = false;
        g_infStamina = false;
        g_runSpeedIdx = 0;
        MISC::SET_TIME_SCALE(1.0f);
        MISC::_SET_WEATHER_TYPE_FROZEN(FALSE);
        CLOCK::PAUSE_CLOCK(FALSE, FALSE);
        PLAYER::SET_MAX_WANTED_LEVEL(5);
        Ped ped = PLAYER::PLAYER_PED_ID();
        if (ped.valid()) {
            ENTITY::SET_ENTITY_INVINCIBLE(ped, FALSE);
            PED::SET_PED_CAN_BE_KNOCKED_OFF_VEHICLE(ped, 0);
        }
    }
}

}  // namespace

extern "C" {

KEROSENE_EXPORT int32_t KEROSENE_CALL kerosene_addon_info(KeroseneAddonInfoV1* out) {
    out->abi_major = KEROSENE_ADDON_ABI_MAJOR;
    out->abi_minor = 1;
    std::snprintf(out->id, sizeof out->id, "hybridzod.hybridbuild-optimizer");
    std::snprintf(out->name, sizeof out->name, "HybridBuild Optimizer");
    std::snprintf(out->version, sizeof out->version, "1.1.0");
    return KEROSENE_OK;
}

KEROSENE_EXPORT int32_t KEROSENE_CALL kerosene_addon_init(const KeroseneApiV1* api) {
    if (!api || api->size < sizeof(KeroseneApiV1)) return KEROSENE_UNSUPPORTED_ABI;
    g_api = api;
    void* c = api->context;

    api->register_tick(c, onTick, nullptr);
    if (KEROSENE_API_HAS(api, subscribe)) {
        api->subscribe(c, KEROSENE_EVENT_EFFECTS_OFF, onEvent, nullptr);
    }

    const bool hasNewer = KEROSENE_API_HAS(api, item_set_saved);

    const KeroMenu mainPage = api->menu_create(c, "HybridBuild Optimizer");
    const KeroMenu gfxPage  = api->menu_create(c, "Graphics & Lighting");
    const KeroMenu vehPage  = api->menu_create(c, "Vehicle Mods");
    const KeroMenu plyPage  = api->menu_create(c, "Player & Mission");

    // --- Main Page: FPS Boost ---
    if (hasNewer) api->add_header(c, mainPage, "Live Telemetry");
    api->add_info(c, mainPage, "Frame Rate", "Live smoothed FPS & frame time.", onFpsReadout, nullptr);
    api->add_info(c, mainPage, "Active Density", "Current traffic & crowd multipliers.", onDensityReadout, nullptr);

    if (hasNewer) api->add_header(c, mainPage, "FPS Boost & Density");
    const KeroItem itAutoFps = api->add_toggle(c, mainPage, "Auto-FPS Adaptive Density",
        "Automatically lowers traffic & crowds when FPS dips below 28, restores above 34.", 0, onAutoFps, nullptr);
    const char* presets[] = {
        "Off (Custom Sliders)",
        "Balanced (60%)",
        "High FPS (35%)",
        "Ultra FPS (15%)",
        "Empty World (0%)"
    };
    const KeroItem itPreset = api->add_list(c, mainPage, "FPS Boost Preset",
        "Lower traffic & crowd density in real time for higher, steadier FPS.",
        presets, 5, 0, onFpsPreset, nullptr);
    const KeroItem itTraffic = api->add_int(c, mainPage, "Custom Traffic Density",
        "Traffic multiplier when Preset is Off.", 100, 0, 100, 10, "%d%%", onTrafficPct, nullptr);
    const KeroItem itCrowd = api->add_int(c, mainPage, "Custom Crowd Density",
        "Pedestrian multiplier when Preset is Off.", 100, 0, 100, 10, "%d%%", onCrowdPct, nullptr);
    api->add_action(c, mainPage, "Clear Nearby Clutter",
        "Despawns piled-up vehicles & debris within 140m to fix FPS drops.",
        onClearClutter, nullptr);

    if (hasNewer) api->add_header(c, mainPage, "Submenus");
    api->add_link(c, mainPage, "Graphics & Lighting", "Weather, time-of-day, slow-mo & filter cleanup.", gfxPage);
    api->add_link(c, mainPage, "Vehicle Mods", "Turbo boost, auto-repair, seatbelt & speedometer.", vehPage);
    api->add_link(c, mainPage, "Player & Mission", "God mode, never wanted, super run & 1-tap mission fail.", plyPage);

    // --- Graphics & Lighting Page ---
    if (hasNewer) api->add_header(c, gfxPage, "1-Click Lighting Presets");
    api->add_action(c, gfxPage, "Crisp Noon (Max FPS)",
        "Sunny weather + 12:00 noon + clear post-process tint.", onPresetNoon, nullptr);
    api->add_action(c, gfxPage, "Golden Hour (Best Visuals)",
        "Sunny sunset lighting at 17:30 with vivid reflections.", onPresetGolden, nullptr);
    api->add_action(c, gfxPage, "Clear Neon Night (RT)",
        "Clear 22:30 night sky for crisp RT reflections without rain FPS drops.", onPresetNeonNight, nullptr);
    api->add_action(c, gfxPage, "Clear Timecycle Filter",
        "Removes murky/grainy timecycle post-processing overlays.", onClearTimecycle, nullptr);

    if (hasNewer) api->add_header(c, gfxPage, "Time & Speed");
    api->add_int(c, gfxPage, "Set Hour of Day", "Jump to any hour (0-23).", 12, 0, 23, 1, "%02d:00", onHourSlider, nullptr);
    const char* speeds[] = {"1.0x Normal", "0.75x Slow", "0.50x Cinematic", "0.25x Bullet Time"};
    api->add_list(c, gfxPage, "Game Speed (Slow-Mo)", "Adjust world time scale.", speeds, 4, 0, onTimeScale, nullptr);
    const KeroItem itClearLock = api->add_toggle(c, gfxPage, "Lock Crisp Sunny Weather",
        "Prevents heavy fog/rain transitions that drop FPS.", 0, onLockClearWeather, nullptr);
    const KeroItem itFreezeW = api->add_toggle(c, gfxPage, "Freeze Current Weather",
        "Keeps current weather from changing.", 0, onFreezeWeather, nullptr);
    const KeroItem itFreezeT = api->add_toggle(c, gfxPage, "Freeze Time of Day",
        "Pauses the in-game clock.", 0, onFreezeTime, nullptr);

    // --- Vehicle Mods Page ---
    api->add_info(c, vehPage, "Speed", "Current player or vehicle speed.", onSpeedReadout, nullptr);
    api->add_action(c, vehPage, "Turbo Boost!", "Instant forward speed burst in any car or bike.", onTurboBoost, nullptr);
    const KeroItem itAutoRep = api->add_toggle(c, vehPage, "Auto-Repair & Clean",
        "Automatically fixes damage & washes your vehicle every second.", 0, onAutoRepair, nullptr);
    const KeroItem itSeat = api->add_toggle(c, vehPage, "Seatbelt (No Fall Off)",
        "Prevents getting knocked off bikes or flying out of cars.", 0, onSeatbelt, nullptr);
    api->add_action(c, vehPage, "Repair & Wash Now", "Instantly repairs & cleans current vehicle.", onRepairVehicle, nullptr);
    api->add_action(c, vehPage, "Flip Vehicle Upright", "Sets an upside-down vehicle back on its wheels.", onFlipVehicle, nullptr);

    // --- Player & Mission Page ---
    const KeroItem itGod = api->add_toggle(c, plyPage, "God Mode (Invincible)",
        "Makes your character invincible.", 0, onGodMode, nullptr);
    const KeroItem itNoWant = api->add_toggle(c, plyPage, "Never Wanted",
        "Clears wanted level and locks max wanted to 0.", 0, onNeverWanted, nullptr);
    const char* runRates[] = {"1.0x Normal", "1.35x Fast", "1.75x Super", "2.2x Flash"};
    const KeroItem itRun = api->add_list(c, plyPage, "Run Speed", "Boosts on-foot movement rate.", runRates, 4, 0, onRunSpeed, nullptr);
    const KeroItem itStam = api->add_toggle(c, plyPage, "Unlimited Stamina",
        "Keeps stamina at 100% while sprinting.", 0, onInfStamina, nullptr);
    api->add_action(c, plyPage, "Full Heal & Stamina", "Restores max health and stamina.", onFullHeal, nullptr);
    api->add_action(c, plyPage, "1-Tap Instant Wasted (Skip Helper)",
        "Fails current checkpoint immediately (no confirm wait) - do 3x for game Skip.", onInstantWasted, nullptr);

    // Persist settings across sessions
    if (hasNewer) {
        const KeroItem saved[] = {
            itAutoFps, itPreset, itTraffic, itCrowd,
            itClearLock, itFreezeW, itFreezeT,
            itAutoRep, itSeat, itGod, itNoWant, itRun, itStam
        };
        for (KeroItem h : saved) api->item_set_saved(c, h, 1);
    }

    return KEROSENE_OK;
}

KEROSENE_EXPORT void KEROSENE_CALL kerosene_addon_shutdown(void) {
    MISC::SET_TIME_SCALE(1.0f);
    g_api = nullptr;
}

}  // extern "C"
