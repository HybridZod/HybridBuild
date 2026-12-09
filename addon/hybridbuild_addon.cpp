// HybridBuild Optimizer Addon for Kerosene (Addon API 1.1)
// Real-time FPS boost (traffic/crowd density scaling, clutter cleanup),
// crisp lighting/weather presets, and PC quality-of-life tools.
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
bool g_lockClearWeather = false;
bool g_freezeWeather = false;
bool g_freezeTime = false;

// Live telemetry
float g_smoothFps = 0.0f;
float g_smoothMs = 0.0f;
float g_speedKmh = 0.0f;
double g_weatherTimer = 0.0;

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

float activeTrafficScale() {
    switch (g_fpsPreset) {
        case 1: return 0.60f;
        case 2: return 0.35f;
        case 3: return 0.15f;
        case 4: return 0.00f;
        default: return static_cast<float>(g_trafficPct) / 100.0f;
    }
}

float activeCrowdScale() {
    switch (g_fpsPreset) {
        case 1: return 0.60f;
        case 2: return 0.35f;
        case 3: return 0.15f;
        case 4: return 0.00f;
        default: return static_cast<float>(g_crowdPct) / 100.0f;
    }
}

void applyWeatherNow(const char* name, bool freeze) {
    Hash h = joaat(name);
    MISC::SET_WEATHER_TYPE(h, TRUE, TRUE, FALSE, 0.0f, FALSE, FALSE);
    MISC::_SET_WEATHER_TYPE_FROZEN(freeze ? TRUE : FALSE);
}

void notify(const char* msg) {
    if (g_api) g_api->notify(g_api->context, msg);
}

// --- Menu Callbacks ---

void onFpsPreset(void*, int32_t v) {
    g_fpsPreset = v;
    if (v == 0) notify("HybridBuild: FPS Preset Off (using custom sliders)");
    else if (v == 1) notify("HybridBuild: Balanced FPS (60% traffic & crowds)");
    else if (v == 2) notify("HybridBuild: High FPS (35% traffic & crowds)");
    else if (v == 3) notify("HybridBuild: Ultra FPS (15% traffic & crowds)");
    else if (v == 4) notify("HybridBuild: Empty World (0% traffic & crowds)");
}

void onTrafficPct(void*, int32_t v) { g_trafficPct = v; }
void onCrowdPct(void*, int32_t v) { g_crowdPct = v; }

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

void onClearClutter(void*) {
    Ped ped = PLAYER::PLAYER_PED_ID();
    if (!ped.valid()) return;
    Vector3 pos = ENTITY::GET_ENTITY_COORDS(ped, TRUE);
    MISC::CLEAR_AREA(pos, 140.0f, 0);
    notify("HybridBuild: Cleared nearby vehicles & clutter");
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

void onRepairVehicle(void*) {
    Ped ped = PLAYER::PLAYER_PED_ID();
    if (!ped.valid()) return;
    Entity veh = PED::GET_VEHICLE_PED_IS_USING(ped, FALSE);
    if (!veh.valid()) {
        notify("HybridBuild: Enter a vehicle first");
        return;
    }
    VEHICLE::SET_VEHICLE_FIXED(veh);
    VEHICLE::SET_VEHICLE_DIRT_LEVEL(veh, 0.0f);
    notify("HybridBuild: Vehicle repaired & washed");
}

void onFullHeal(void*) {
    Ped ped = PLAYER::PLAYER_PED_ID();
    if (!ped.valid()) return;
    int maxHp = ENTITY::GET_ENTITY_MAX_HEALTH(ped, FALSE);
    if (maxHp <= 0) maxHp = 200;
    ENTITY::SET_ENTITY_HEALTH(ped, maxHp, ped, FALSE, FALSE);
    notify("HybridBuild: Health restored");
}

void onFpsReadout(void*, char* out, uint32_t cap) {
    if (g_smoothFps > 0.1f) {
        std::snprintf(out, cap, "%.1f FPS (%.1f ms)", g_smoothFps, g_smoothMs);
    } else {
        std::snprintf(out, cap, "Measuring...");
    }
}

void onDensityReadout(void*, char* out, uint32_t cap) {
    std::snprintf(out, cap, "Traffic %.0f%% | Crowds %.0f%%",
        activeTrafficScale() * 100.0f, activeCrowdScale() * 100.0f);
}

void onSpeedReadout(void*, char* out, uint32_t cap) {
    float mph = g_speedKmh * 0.621371f;
    std::snprintf(out, cap, "%.0f km/h (%.0f mph)", g_speedKmh, mph);
}

// Per-frame tick (runs on script/UI fiber)
void onTick(void*, double dt) {
    // 1. Live FPS & frame-time smoothing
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

    // 3. Periodic clear-weather lock reinforcement
    if (g_lockClearWeather) {
        g_weatherTimer += dt;
        if (g_weatherTimer >= 5.0) {
            g_weatherTimer = 0.0;
            MISC::_SET_WEATHER_TYPE_FROZEN(TRUE);
        }
    }

    // 4. Update speedometer readout
    Ped ped = PLAYER::PLAYER_PED_ID();
    if (ped.valid()) {
        Entity veh = PED::GET_VEHICLE_PED_IS_USING(ped, FALSE);
        Entity target = veh.valid() ? veh : ped;
        g_speedKmh = ENTITY::GET_ENTITY_SPEED(target) * 3.6f;
    }
}

void onEvent(void*, const KeroEventV1* e) {
    if (e && e->type == KEROSENE_EVENT_EFFECTS_OFF) {
        g_fpsPreset = 0;
        g_trafficPct = 100;
        g_crowdPct = 100;
        g_lockClearWeather = false;
        g_freezeWeather = false;
        g_freezeTime = false;
        MISC::_SET_WEATHER_TYPE_FROZEN(FALSE);
        CLOCK::PAUSE_CLOCK(FALSE, FALSE);
    }
}

}  // namespace

extern "C" {

KEROSENE_EXPORT int32_t KEROSENE_CALL kerosene_addon_info(KeroseneAddonInfoV1* out) {
    out->abi_major = KEROSENE_ADDON_ABI_MAJOR;
    out->abi_minor = 1;
    std::snprintf(out->id, sizeof out->id, "hybridzod.hybridbuild-optimizer");
    std::snprintf(out->name, sizeof out->name, "HybridBuild Optimizer");
    std::snprintf(out->version, sizeof out->version, "1.0.0");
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
    const KeroMenu gfxPage = api->menu_create(c, "Graphics & Lighting");
    const KeroMenu qolPage = api->menu_create(c, "Quick Tools");

    // --- Main Page: FPS Boost ---
    if (hasNewer) api->add_header(c, mainPage, "Live Telemetry");
    api->add_info(c, mainPage, "Frame Rate", "Live smoothed FPS & frame time.", onFpsReadout, nullptr);
    api->add_info(c, mainPage, "Active Density", "Current traffic & crowd multipliers.", onDensityReadout, nullptr);

    if (hasNewer) api->add_header(c, mainPage, "FPS Boost & Density");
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

    if (hasNewer) api->add_header(c, mainPage, "Pages");
    api->add_link(c, mainPage, "Graphics & Lighting", "Crisp weather, time-of-day presets & filter cleanup.", gfxPage);
    api->add_link(c, mainPage, "Quick Tools", "Instant repair, full heal & live speedometer.", qolPage);

    // --- Graphics & Lighting Page ---
    if (hasNewer) api->add_header(c, gfxPage, "1-Click Lighting Presets");
    api->add_action(c, gfxPage, "Crisp Noon (Max FPS)",
        "Sunny weather + 12:00 noon + clear post-process tint (no heavy fog/rain).",
        onPresetNoon, nullptr);
    api->add_action(c, gfxPage, "Golden Hour (Best Visuals)",
        "Sunny sunset lighting at 17:30 with vivid reflections.",
        onPresetGolden, nullptr);
    api->add_action(c, gfxPage, "Clear Neon Night (RT)",
        "Clear 22:30 night sky for crisp RT reflections without rain FPS drops.",
        onPresetNeonNight, nullptr);
    api->add_action(c, gfxPage, "Clear Timecycle Filter",
        "Removes murky/grainy timecycle post-processing overlays.",
        onClearTimecycle, nullptr);

    if (hasNewer) api->add_header(c, gfxPage, "Locks");
    const KeroItem itClearLock = api->add_toggle(c, gfxPage, "Lock Crisp Sunny Weather",
        "Prevents heavy fog/rain transitions that drop FPS.", 0, onLockClearWeather, nullptr);
    const KeroItem itFreezeW = api->add_toggle(c, gfxPage, "Freeze Current Weather",
        "Keeps current weather from changing.", 0, onFreezeWeather, nullptr);
    const KeroItem itFreezeT = api->add_toggle(c, gfxPage, "Freeze Time of Day",
        "Pauses the in-game clock.", 0, onFreezeTime, nullptr);

    // --- Quick Tools Page ---
    api->add_info(c, qolPage, "Speed", "Current player or vehicle speed.", onSpeedReadout, nullptr);
    api->add_action(c, qolPage, "Repair & Wash Vehicle",
        "Instantly fixes damage and cleans dirt on your current vehicle.",
        onRepairVehicle, nullptr);
    api->add_action(c, qolPage, "Full Heal",
        "Restores player health to maximum.",
        onFullHeal, nullptr);

    // Persist settings across sessions
    if (hasNewer) {
        const KeroItem saved[] = {itPreset, itTraffic, itCrowd, itClearLock, itFreezeW, itFreezeT};
        for (KeroItem h : saved) api->item_set_saved(c, h, 1);
    }

    return KEROSENE_OK;
}

KEROSENE_EXPORT void KEROSENE_CALL kerosene_addon_shutdown(void) {
    g_api = nullptr;
}

}  // extern "C"
