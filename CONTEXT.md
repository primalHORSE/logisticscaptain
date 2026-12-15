# Logistic Captain: project notes

Unity 6000.3.0f1 (HDRP) helicopter sim, TrackMania style: each level is a JSON file
(see `LEVELS.md`). Start on pad A, lift off (clock starts), fly the gates, land on pad B without
crashing. Fastest runs are saved as ghosts that race you. Open `Assets/Flightsim/FlightTest.unity` and press Play.

## Controls
W/S cyclic fwd/back, A/D cyclic left/right, Q/E pedals, Shift/Ctrl collective,
mouse wheel fine collective, T SAS mode (attitude hold / rate command),
K engine on/off (shut down in flight to practise autorotation), R restart level,
N / B next / previous level, H help.
Gamepad: left stick cyclic, right stick X pedals, triggers collective, Y SAS mode, Start restart.

## Architecture (`Assets/Flightsim/Scripts`, namespace `LogisticCaptain`)
- `Controls/HelicopterFlightModel`: self-contained 6-DOF sim (sub-stepped semi-implicit Euler).
  Rotor thrust at the hub along the tilted disk, torque-balance rotor RPM (autorotation falls
  out naturally), tail rotor / fin / stabilizer, SAS, skid gear with static friction,
  crash detection. Unity physics is not used; the Rigidbody is kinematic and the transform is
  interpolated between fixed ticks.
- `HelicopterConfig`: all tunables. One instance, owned by `FlightState.config`.
  Scene-saved values override code defaults; use FlightState's "Reset Config To Code Defaults".
- `FlightState`: live data written by the flight model, read by HUD / camera / mission.
- `TerrainGenerator` + `TerrainSampler`: one metre heightfield [z, x] feeds the rendered
  Terrain and the analytic ground sampler. No terrain collider.
- `Level/`: `LevelDefinition` (JSON data, content hash), `BuiltInLevels`, `LevelStorage`
  (persistentDataPath/Levels), `LevelBuilder` (pads, gates, obstacle visuals), `GateMarker`,
  `ObstacleWorld` (analytic obstacle collision queried by the flight model), `Ghost.cs`
  (GhostData file format, GhostStorage, GhostRecorder, GhostPlayer).
- `MissionManager`: loads a level (builds terrain from its settings, pads, gates, obstacles),
  runs the clock, gates, finish detection, medals, personal bests, ghost splits.
  `TerrainGenerator.buildOnAwake` is off in the scene; the mission builds the terrain.
- `HUD`, `ChaseCamera`, `HelicopterVisual`, `WindSampler`, `FlightControls`, `MaterialUtil`.
- `Graphics/`: procedural art made in code, no imported assets. `ProceduralTextures` (panel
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

## Next
- Tune feel in play (SAS gains, tail authority, gear damping) via the FlightState config.
- Medal times in `BuiltInLevels` are placeholders: fly each level and set real ones.
- Ghost is opaque unlit cyan; gate crossing tests the CG only; obstacles need >= 3 m thickness.
- In-game level editor, online ghost sharing, audio (rotor, engine), pad lights.
- Clean up: `Assets/_Recovery/` (editor crash recovery scenes) and `Packages/manifest.json.bak-ai-conflict`.
