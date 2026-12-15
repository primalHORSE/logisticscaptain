# Logistic Captain: project notes

Unity 6000.3.0f1 (HDRP) helicopter sim. Fly from pad A (map centre) to pad B
(3500, -3200) and land. Open `Assets/Flightsim/FlightTest.unity` and press Play.

## Controls
W/S cyclic fwd/back, A/D cyclic left/right, Q/E pedals, Shift/Ctrl collective,
mouse wheel fine collective, T SAS mode (attitude hold / rate command),
K engine on/off (shut down in flight to practise autorotation), R restart, H help.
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
- `MissionManager`, `HUD`, `ChaseCamera`, `HelicopterVisual`, `WindSampler`, `FlightControls`, `MaterialUtil`.

Body axes: nose +Z, right +X, up +Y. Transform origin is the centre of gravity.

## Status
Rewritten without access to the Unity editor: code was reviewed by hand and the dynamics were
checked against a headless Python port (hover, gusts, pedal turns, VRS, autorotation, hard
landings, slope parking, terrain impact). It has NOT been compiled or flown in Unity yet.
First step next session: open the project, fix any compile errors, fly it.

## Next
- Tune feel in play (SAS gains, tail authority, gear damping) via the FlightState config.
- HDRP look pass: Global Volume (exposure, bloom, AO), terrain detail, trees.
- Audio (rotor, engine), landing pad lights, more missions.
- Cleanup: `Assets/_Recovery/` (editor crash recovery scenes) and `Packages/manifest.json.bak-ai-conflict`.
