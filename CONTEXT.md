# Logistic Captain: project notes

Unity 6000.3.0f1 (HDRP) helicopter sim, TrackMania style: each level is a JSON file
(see `LEVELS.md`). 3-2-1-GO on pad A (the clock starts for everyone), fly the gates, land on pad B without
crashing. Fastest runs are saved as ghosts that race you. Open `Assets/Flightsim/FlightTest.unity` and press Play.

## Controls
Modelled on WARDOGS. Standard layout: Shift/Ctrl collective (springs back to neutral = hover power),
W/S nose down/up, A/D roll, Q/E yaw, mouse = pitch and roll, Left Alt free look, C camera.
Mouse Pilot layout (menu): W/S collective, A/D yaw, mouse or arrows cyclic.
Z all flight assists off/on (Elite style), T Auto-Hover, 8 Turn Coordination, Y all assists off, K engine.
Enter last checkpoint (twice: standing), R or Delete restart, G ghosts, N / B level, H help, U HUD,
Esc or P menu (layout, mouse, the four assists, ghosts, levels).
Gamepad: left stick cyclic, right stick X yaw, triggers collective, Y Auto-Hover, X assists, B respawn,
Select camera, Start restart.
Joystick (Extreme 3D Pro): stick cyclic, twist yaw, throttle flap collective (centre = neutral, pull back =
climb), hat collective, button 3 Auto-Hover, button 4 engine, button 7 all assists off.

## Architecture (`Assets/Flightsim/Scripts`, namespace `LogisticCaptain`)
- `Controls/HelicopterFlightModel`: self-contained 6-DOF sim (sub-stepped semi-implicit Euler).
  Rotor thrust at the hub along the tilted disk, torque-balance rotor RPM (autorotation falls
  out naturally), tail rotor / fin / stabilizer, flight assists (Stability = rate command with attitude
  hold, Auto-Hover, Envelope Limits, Turn Coordination), sprung collective, checkpoint respawn, skid gear with static friction,
  crash detection. Unity physics is not used; the Rigidbody is kinematic and the transform is
  interpolated between fixed ticks.
- `HelicopterConfig`: all tunables. One instance, owned by `FlightState.config`.
  Scene-saved values override code defaults; use FlightState's "Reset Config To Code Defaults"
  (it resets the instance in place, so cached references keep working).
- `FlightState`: live data written by the flight model, read by HUD / camera / mission.
- `TerrainGenerator` + `TerrainSampler`: one metre heightfield [z, x] feeds the rendered
  Terrain and the analytic ground sampler. No terrain collider. `SampleHeight` returns the water
  surface over a lake; `SampleBed` returns the ground under it.
- `Landscape/`: the Red Feather Lakes country. `LandscapeShape` (the landform as a thread-safe
  function of position: hills, granite domes, lakes, far range, forest cover), `HeightfieldErosion`
  (rain + talus), `Backdrop` (terrain edge to an 11.5 km horizon), `LakeSurface`, `LandscapeMaterials`,
  `FoliageMeshes` / `RockMeshes` (procedural models with LODs), `InstancedField` (trees and rocks:
  grid, LOD, frustum culling, 500 per batch), `GroundCover` (grass around the camera).
- `Level/`: `LevelDefinition` (JSON data, content hash), `BuiltInLevels`, `LevelStorage`
  (persistentDataPath/Levels), `LevelBuilder` (pads, gates, obstacle visuals), `GateMarker`,
  `ObstacleWorld` (analytic obstacle collision queried by the flight model), `Ghost.cs`
  (GhostData file format, GhostStorage, GhostRecorder, GhostPlayer).
- `Brand` (colours, time formats), `Graphics/BrandMark` (the pH emblem as a mesh, generated from the official
  SVG), `UiKit` (shared UI factory), `FlightSettings` (player options in PlayerPrefs).
- The race clock counts physics ticks in `MissionManager.FixedUpdate` (order 150, after the flight model).
  Ghost samples, gate splits and gusts all use it, so timing does not depend on frame rate.
- Bump `GhostStorage.RulesVersion` when a physics or clock change makes old times unfair.
- `MissionManager`: loads a level (builds terrain from its settings, pads, gates, obstacles),
  runs the clock, gates, finish detection, medals, personal bests, ghost splits.
  `TerrainGenerator.buildOnAwake` is off in the scene; the mission builds the terrain.
- `HUD`, `ChaseCamera`, `HelicopterVisual`, `WindSampler`, `FlightControls`, `MaterialUtil`.
- `Graphics/`: procedural airframe art made in code. `ProceduralTextures` (panel
  skin + sobel normal for the paint at up to 2048 px, span-wise blade skin with warning band,
  4-octave tiling noise for terrain layers), `HeliMeshes` (lathed fuselage/canopy at 48
  segments, tapered boom, fin, 8-point airfoil blade with 18 span sections), `HeliMaterials`
  (HDRP paint / glass / emissive, degrades to URP or built-in), `WorldGraphics` (runtime
  Global Volume: ACES tonemap, post-exposure + S-curve colour grade, high-quality bloom,
  screen-space ambient occlusion, vignette).

Body axes: nose +Z, right +X, up +Y. Transform origin is the centre of gravity.

## Status
Compiles clean and flies: the flight-model rewrite was verified in play mode (stable hover) and
committed (470bdd7). Two graphics passes are in and verified in play mode with zero console
errors/warnings: painted panel skin, canopy glazing, blade warning bands, textured terrain splats
with normal maps, post stack with bloom on the nav lights — plus a quality pass raising the HDRP
pipeline asset (SSR + transparent SSR, 4X MSAA, volumetric clouds/volumetrics on), adding SSAO and
ACES + colour-curve grading, and bumping texture/mesh/splat resolutions (skin 2048 px, terrain
splats 1024, fuselage lathes 48 segments, blade 8-pt airfoil × 18 sections).

### Race, ghosts, WARDOGS controls, primalHORSE look (Dec 2026) - NOT YET RUN IN UNITY
Built on top of the landscape below, again without a Unity editor: the scripts were compiled as C# 9 against
hand-written stand-ins for the Unity API and the real game code was run on them. An autopilot flew all four
levels through `FlightControls`. Not covered: HDRP rendering, real input devices, the Input System at runtime.

- Ghosts: your best plus up to four rivals at once, name tags, colours, fade when close, splits and a live gap.
- Fixed on the way: pause menu buttons had no EventSystem and the level list showed no names; a best time
  whose ghost file was lost never got a new ghost; a level updated on launch was played in its old version,
  orphaning that session's ghost; gusts followed the wall clock, so no two runs had the same air; fuselage,
  canopy, fin and blades were wound inside out, blades started half a radius from the hub, the boom
  tapered backwards.
- Handling measured in that harness: about 300 km/h level cruise, 310 to 100 km/h in about 8 s, hover hands off.
- `Resources/GhostMaterial.mat` exists so builds keep the transparent HDRP/Unlit variant.

### Red Feather Lakes landscape (Dec 2026) - NOT YET RUN IN UNITY
Built without access to a Unity editor. The scripts were type-checked as C# 9 against hand-written
Unity stubs, HDRP names were checked against the 6000.3 source, and the generator was run outside
Unity with the results rendered in Blender (`Screenshots/preview/`). Those images show the real
terrain, meshes, textures and placement, but not HDRP lighting, clouds or frame rate.

- Why the old maps were flat and empty: `ThermalErode` compared cells with a scratch buffer that held
  only one row, collapsing the map to the valley floor; the forest drew every pine in one
  `DrawMeshInstanced` call (limit 1023), so the batch disabled itself; `RaiseMountains` never ran.
  All three are replaced.
- Art direction: early October around Dowdy Lake. Gold parks with sage, ponderosa / spruce / lodgepole
  by slope and aspect, aspen on damp ground, dead standing pines, jointed pink-tan granite, dark
  lakes, the Mummy Range on the horizon. Still nothing artificial except pads and gates.
- All four built-in levels were rebuilt around it. Their hashes changed, so old personal bests and
  ghosts no longer apply, and stored level JSONs are refreshed on launch.
- Gameplay: lakes crash you ("DITCHED"); boulders over about 2.6 m tall are solid on every level;
  trunks are solid only with `solidTrees`. Obstacles sit in a hash grid, so counts are cheap.
- Textures are painted by `Tools/landscape_textures.py` into `Resources/Landscape`;
  `Editor/LandscapeTextureImporter` sets import options from the file suffix.
- `HDRP High Fidelity.asset`: SSR and volumetric clouds are now on (they were off there). Fog, clouds
  and shadow distance are set in `WorldGraphics.AddAtmosphere`.
- Cost estimate from the preview harness: 3-5 M triangles, 700-1,700 draws and 60-105k instances in
  view; about 8-11 s to build a level on two cores. If it is slow, lower `treeBudget` on
  ScatterForest first, then `reach` / `density` on GroundCover, then turn clouds off.

## Next
- First play-mode check of the landscape: console clean, ground textures and normals, tree cut-outs,
  water reflections, cloud look, exposure, frame rate, level load time.
- Fly all four levels: the First Flight ridge, the span and gap in Under the Bridge.
- Player builds: landscape materials are created at runtime, so their HDRP shader variants may be
  stripped. Test a build early; the fix is to ship them as material assets.
- Check in play: ghost transparency, emblem on pads and doors, mouse feel, menu clicks.
- Tune feel in play via the FlightState config (`pitchRateMaxDeg`, `rollRateMaxDeg`, `envelope*`, `hoverAssist*`).
- Medal times come from the autopilot. Fly each level and set `authorTime`.
- Gate crossing tests the CG only; obstacles need >= 3 m thickness.
- In-game level editor, online ghost sharing, audio (rotor, engine), pad lights.
- Clean up: `Assets/_Recovery/` (editor crash recovery scenes) and `Packages/manifest.json.bak-ai-conflict`.
