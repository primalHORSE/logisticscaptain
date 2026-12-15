# Logistic Captain — Project Context Document

> Snapshot of all work completed to date (updated 2026-12-17). Read this file to
> resume work without prior session context.

## Goal

A 3D helicopter flight simulator game built from scratch in Unity. Objective: fly
from point A to point B without crashing. Realistic flight physics with
joystick / keyboard / mouse controls. Current dual task: flight stability &
consistency fixes (nearly done) + graphics quality pass (HDRP post-processing,
not started).

## Stack & Environment

- **Engine:** Unity 6000.3.0f1 (HDRP), driven live via the Unity CLI + the
  project's Pipeline package (com.unity.pipeline). Editor on port 7800;
  `unity status --project-path .` should report `ready`.
- **Project root:** this directory. Not yet a git repository.
- **Scene:** `Assets/Flightsim/FlightTest.unity` (~29 KB, saved) — HDRP sun/sky
  fog volume + flight-sim hierarchy (see below). Terrain is NOT in the scene
  file; it's built at runtime each play session by TerrainGenerator (exec order
  -100).
- **Layer:** custom `Ground` layer at index 8 (`ProjectSettings/TagManager.asset`).
- **Editor settings:** Enter Play Mode Options enabled with domain reload
  DISABLED (`ProjectSettings/EditorSettings.asset`, options 0) — objects persist
  between play sessions unless Restart() repositions them.
- **Joystick:** 0 attached; a claimed "stick drift" was exonerated — probe
  confirmed command fields = 0.00 during crashes.

## Axis convention (important — many bugs came from this)

Body axes: **nose = +Z, lateral (right) = +X, up = +Y** (Unity built-in
convention). Torque mapping: x = pitch, y = yaw, z = roll. Drag/fin/rotor
direction signs were corrected with this convention in mind.

## Architecture (all scripts compile clean)

All game code is namespaced `LogisticCaptain` under `Assets/Flightsim/Scripts/`:

| File | Purpose |
|---|---|
| `HelicopterConfig.cs` | Plain C# config: mass 1250 kg, rotor R 5.15 m / 390 RPM, inertias (yaw 2200, pitch 3200, roll 3000 kg·m²), gear (height 0.95, stiffness 90000, damping 9000), engine 900 kW, wind, drag areas, `rotorBladeDragCoef`. |
| `FlightState.cs` | MonoBehaviour singleton; live flight data (airspeed, RPM, AGL, wind, VRS, autorotation, fuel, OnCrash/OnLanded/OnEngineFailure). `SampleGround` (~line 70) raycasts 4 points (±3 m) on "Ground" layer. |
| `Controls/HelicopterFlightModel.cs` | 6-DOF physics (fixed-step sub-stepped), engine/RPM governor, tilted-disc thrust, ground effect, VRS, analytic skid gear, crash logic, phases. `Start()` calls `Restart()` which spawns at `TerrainGenerator.OriginPad` + gearHeight+0.05 (lines ~108-135). Self-bootstraps state+cfg in Awake. |
| `Controls/HelicopterVisual.cs` | Procedural helicopter mesh (blue body, dark rotor), wires craftRoot/rotors. Colors set via `Shader.Find("HDRP/Lit")` chain. |
| `Input/FlightControls.cs` | Keyboard/mouse (+joystick when present) → collective/cyclic/pedal commands. Owns `collective` field. |
| `TerrainGenerator.cs` | Builds 8000 m (1025²) TerrainData at Awake; **normalizes metre heights to 0..1 before `SetHeights`** (Clamp01 bug fix); flattens pads (plateH=40 m absolute, originPad (0,0), destPlate (3500,−3200)); **adds TerrainCollider** (new); **procedural splat map + grass/rock/snow TerrainLayers** (new, `ApplySurfaceAppearance`); self-adds + binds TerrainSampler. |
| `TerrainSampler.cs` | REWRITTEN: bypasses native `Terrain.SampleHeight` (permanently stale after runtime SetHeights); bilinear-samples `TerrainData.GetHeights` directly via `SampleFromTerrain` (handles rotation/lossyScale). API: `SampleHeight(float x, float z)`, `SampleHeight(Vector2)` (MissionManager/HelicopterFlightModel pass Vector2), `BindHeightfield`, `SampleNormal`, `Instance`. |
| `WindSampler.cs` | Base wind (2.5, 0, 0) m/s + Perlin gusts. |
| `ChaseCamera.cs` | Smooth chase camera on Main Camera. |
| `HUD.cs` | On-screen instruments. |
| `MissionManager.cs` | Pads via TerrainSampler heights; detects takeoff/landing/win. |

## Scene hierarchy (saved in FlightTest.unity)

- `__FlightSim` — TerrainGenerator (-100), WindSampler, MissionManager, HUD
- `Helicopter` — Rigidbody, FlightState, HelicopterFlightModel, FlightControls,
  HelicopterVisual (identity transform is fine; Restart() repositions at runtime)
- `Main Camera` — camera + ChaseCamera
- HDRP: Sun, Sky and Fog Volume, StaticLightingSky

## Bugs found & fixed (chronological, condensed)

1. Compile errors → clean (offline Roslyn + live recompile).
2. Missing `Ground` layer → created at index 8 (TagManager, persisted).
3. URP/Lit shader null under HDRP → HDRP-first shader chain.
4. Null cfg NRE → Awake self-bootstraps state+cfg.
5. Axis→inertia torque mapping wrong → x=pitch, y=yaw, z=roll + rate governor.
6. World-frame damping → converted to body frame in ComputeStabilityTorques.
7. Duplicate FlightState stolen by HelicopterVisual → reuse existing instance.
8. Sampler never bound → TerrainGenerator adds/binds TerrainSampler itself.
9. Yaw pinned + rotor not spooling → tail torque needed `tailBoomLength` lever
   arm; profile drag 100× low → `rotorBladeDragCoef 0.00015` (≈88 kW at RPM).
10. Drag-area swap, fin-sign, gear-yaw-brake fixes.
11. **Craft never spawned / "already crashed"** — scene hierarchy wasn't saved
    (fix recipe: MarkSceneDirty + SaveOpenScenes) AND there was no spawn logic
    (fix: Start() → Restart()).
12. **SetHeights normalization** — heights were metres but SetHeights expects
    0..1 normalized × size.y → `Clamp01(h/size.y)` added. Before: terrain 7×
    too high, spawn y≈261; after: correct scale.
13. **Native Terrain.SampleHeight is permanently stale** after runtime
    SetHeights on a runtime TerrainData. Proven: data reads correct 40.0 m at
    map center while SampleHeight still returned 113.32 forever; heightmap
    spike test (setter writes cell → data updates, sampler unchanged);
    full-range mismatch (data 0..221 m vs sampler 0..154 m); reassigning
    terrainData to itself does NOT refresh it either. **Fix: TerrainSampler
    rewritten to bilinear GetHeights sampling** — verified live: h(0,0) = 40.00.
14. **No TerrainCollider** — Physics.Raycast on Ground layer missed the map
    entirely. Fixed: TerrainCollider added in BuildTerrain; rays now hit.
    **REMAINING:** the collider's baked height is stale (ray at map center
    still hits 113.32 — the same old stale value) even after reassigning
    terrainData. Physics ground contact may still be wrong; ideas: build
    heights before assigning terrainData anywhere, or bake a MeshCollider,
    or force terrain reimport of the runtime data. (Analytic sampler IS
    correct, so flight-model logic using it is fine.)
15. **TerrainLayer is not a ScriptableObject in Unity 6** — use
    `new TerrainLayer()`, not `ScriptableObject.CreateInstance<TerrainLayer>()`
    (CS0311). `TerrainLayer.diffureTileOffset` spelling from docs is wrong —
    it's `tileSize`.

## Key Unity/editor gotchas while driving this project

- **Unfocused editor freeze**: play mode can advance ~0 frames when unfocused.
  Identical probe readings (t/vel/pos) across runs = frozen, not broken.
  Workaround: eval `UnityEngine.Application.runInBackground = true;` then
  verify `frameCount` increments across `unity status` polls (fields
  frameCount, playerLoopTicking). The pipeline commands `set_autotick` /
  `editor_set_run_in_background` do NOT exist in this package version — use
  eval. (The old "editor set_auto_tick --persist" recipe is obsolete.)
- **`unity command editor.playmode start|stop`** — output text is unreliable
  ("editor.playmode true"); verify real state via probe/status.
- **`unity command --query <term>`** searches commands+plugins.
  `capture_game_view` does NOT exist in this editor version; there IS a
  `capture` group with 3 commands — enumerate before assuming. No screenshot
  captured yet.
- **eval syntax**: single-line only; `new float[,]{{...}}` fails CS1586 — use
  `GetHeights(x,y,1,1)` / mutate / `SetHeights`. Filter error output with
  `grep -vE "^\s+at "`. `Object.FindObjectsByType<T>` needs BOTH enums:
  `(FindObjectsInactive.Include, FindObjectsSortMode.None)`.
- Terrain rebuilds each play session; with domain reload disabled, code changes
  need a recompile + playmode restart.
- Keyboard input in play mode may need the Game view focused; for physics tests
  direct field pokes (eval `fm.collectiveCmd = …`) work.

## Tooling

- **/tmp/ls_eval/** — eval helpers: `setup_dbg.cs` (arm collective 0.72),
  `phase.cs`, `writelog.cs`, `probe_*.cs`. Feed via
  `unity command eval "$(cat file)" --project-path .`.
  Flight trace: 50 fields via fm.DebugLog → writelog.cs → /tmp/ls_eval/fm_trace2.log.
- **/tmp/ts_new.cs** — backup of the rewritten TerrainSampler source.
- Hover thrust ≈ 12.3 kN at FullCollectiveCt=0.62; test collective 0.72.
- **Graphics plan (not started):** active RP via
  `AssetDatabase.GUIDToAssetPath("b9f3086da92434da0bc1518f19f0ce86")`; HDRP
  assets in `Assets/Flightsim/Scene/` (Balanced/High Fidelity/Performant +
  SkyandFogSettingsProfile) and `Assets/Settings/HDRPDefaultResources/HDRenderPipelineAsset.asset`.
  Scene has "Sky and Fog Volume" GO; no Global Volume/Bloom/AO yet. Pipeline
  groups settings.graphics / settings.quality may help. Terrain is now
  splat-mapped (grass/rock/snow) — screenshots pending a working capture command.
- Verify-spawn probe (`probe_spawn2.cs`) checks flight-model count, h(0,0),
  heliPos, TerrainCollider presence, down-raycast hit — expected h=40.00,
  heliPos≈(0, 40.95, 0).

## Verification status (latest)

- ✅ All scripts compile clean after TerrainCollider + splat-map + sampler fixes.
- ✅ New bilinear TerrainSampler: h(0,0) = 40.00 (was 113.32 stale native).
- ✅ TerrainCollider present; Physics.Raycast hits terrain (no longer misses).
- ✅ Spawn logic works (Restart() at pad, identity rotation, single flight
  model, frames advancing with runInBackground=true).
- ⚠️ Craft observed climbing off the pad in live probe — spawn+rise expected;
  needs a clean 2–3 min stability flight at collective 0.72 to confirm control.
- ⚠️ TerrainCollider baked height appears stale (ray hits 113.32 = old value) —
  gear/ground physics may use wrong ground height until bug 14 is resolved.
- ❌ Clean stability flight not yet logged/analyzed.
- ❌ Graphics quality pass not started.

## Next steps

1. **Fix stale TerrainCollider geometry** (bug 14): investigate build order /
   force rebuild (e.g. null-assign terrain.terrainData then re-assign was
   already tried and failed — consider MeshCollider baked from the heightmap,
   or building the TerrainData completely before any Terrain component uses
   it).
2. **Stability verification flight**: setup_dbg.cs arms collective 0.72 +
   debug logging; run 2–3 min; poll phase.cs; writelog.cs → analyze trace.
   Success: near-vertical climb, |pitch/roll| < ~15°, bounded rates, no Crashed.
3. **Graphics (HDRP)**: find the working capture command; create Global Volume
   + VolumeProfile (Bloom, Ambient Occlusion, Color Adjustments), possibly
   extending the existing "Sky and Fog Volume"; check settings.graphics/quality
   pipeline groups; evaluate the HDRP asset presets.
4. **Cleanup**: delete `Assets/Flightsim/DevTools/StabilityProfiler.cs`;
   remove /tmp scratch; persist scene (MarkSceneDirty + SaveOpenScenes);
   consider `git init` + Unity .gitignore (project still not a repo).

## Useful config values

| Parameter | Value |
|---|---|
| mass | 1250 kg |
| rotor | R 5.15 m, 390 RPM nominal, inertias via cfg.inertia{Yaw,Pitch,Roll} |
| gear | height 0.95 m, stiffness 90000 N/m (×0.25 per skid), damping 9000 N·s/m |
| engine | 900 kW max, 10 % idle floor, spool 0.5 1/s |
| terrain | 8000 m span, 1025² heightfield; pads (0,0) & (3500,−3200); pads flattened to 40 m abs |
| wind | base (2.5, 0, 0) m/s + gusts |
| crash | sink > crashImpactSpeed, or tilt > 40° at > 6 m/s (touchdown only) |
| hover | ≈ 12.3 kN at FullCollectiveCt 0.62; test collective 0.72 |