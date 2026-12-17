# Levels, missions and ghosts

A level is one JSON file. The game loads every `*.json` in the **Levels folder** at start-up, and `N` / `B` switch between them in play. `Esc` (or `P`) opens the pause menu, where you can resume, restart, quit to desktop, adjust settings, or pick a level from the list with your best times.

## Where things live

Unity's `Application.persistentDataPath`:

| What | Folder |
|---|---|
| Levels | `<persistentDataPath>/Levels/*.json` |
| Ghosts | `<persistentDataPath>/Ghosts/<levelId>/*.ghost` |
| Personal bests | PlayerPrefs, key `lc_best_<levelId>_<levelHash>-r<rules>` |

Typical `persistentDataPath`: Linux `~/.config/unity3d/<Company>/<Product>`, Windows `%USERPROFILE%\AppData\LocalLow\<Company>\<Product>`. In the Editor, `Application.persistentDataPath` is printed by the `[Mission]` log line, and the built-in levels are written to the Levels folder the first time the game runs with that folder empty. Whenever a stored built-in level differs from the shipped one (medal times included), the stored copy in your Levels folder is replaced with the new shipped version on start-up; hand-edits to built-in level files are not kept, so copy a level under a new `id` to change it. To regenerate manually, use the MissionManager's context menu **Rewrite Built-in Level Files**.

## The run

1. You start on the turquoise pad with the rotor already at flight speed. 3 - 2 - 1.
2. **The clock starts at GO**, for you and every ghost.
3. Fly through the horseshoe gates in order (the turquoise one is next). Any path through the full circle counts, the open heel included, in either direction. Each gate is a checkpoint: your split against your best run flashes up. Levels may have no gates at all; then the terrain itself is the course.
4. Crashed or off line? `Enter` puts you back at the last gate, flying exactly as you crossed it. Press it again at once to start from a standstill there. The clock keeps running. Before the first gate, `Enter` restarts. `R` always restarts at once.
5. Land and come to rest on the eggshell pad within `finishRadius` after all gates. The finish time is the moment you came to rest; the run is confirmed after `settleTime` (1.5 s) of staying still.
6. `timeLimit` ends the attempt, if the level has one.

A better time than your best saves a ghost and shows a medal if you beat a medal time.

## JSON format (formatVersion 1)

```json
{
  "formatVersion": 1,
  "id": "my-level",
  "name": "My Level",
  "author": "me",
  "description": "Shown nowhere yet, for humans.",
  "terrain": {
    "size": 3000, "heightResolution": 513, "maxHillHeight": 60,
    "noiseSeed": 7, "octaves": 5, "baseFrequency": 0.00035,
    "persistence": 0.5, "ridgeBias": 0.15,
    "domainWarp": 0.3, "ridgedMultifractal": 1, "erosionIterations": 24,
  "plateHeight": 30, "plateRadius": 40, "plateBlendRadius": 110,
  "surroundWidth": 900, "surroundHeight": 350, "surroundBlend": 250,
  "valleyFloor": 35, "treeLine": 170, "solidTrees": false,
  "granite": 1, "rangeBearing": 200,
  "lakes": [ { "x": 300, "z": 350, "radius": 150, "stretch": 1.3, "yawDeg": 20, "depth": 7 } ],
  "masks": [
    { "type": "ridge", "widthMeters": 300, "strength": 0.5,
      "points": [ {"x": -1200, "z": -400}, {"x": 1200, "z": -450} ] }
  ]
  },
  "wind": { "baseWind": {"x": 2.5, "y": 0, "z": 0}, "gustAmount": 2.2, "turbulence": 0.15 },
  "start":  { "x": 0, "z": 0 },
  "startHeadingDeg": 90,
  "finish": { "x": 800, "z": 0 },
  "finishRadius": 30,
  "timeLimit": 240,
  "authorTime": 0, "goldTime": 70, "silverTime": 90, "bronzeTime": 120,
  "gates": [
    { "x": 400, "z": 0, "altitude": 25, "radius": 14, "yawDeg": 90 }
  ],
  "obstacles": [
    { "type": "box", "x": 600, "z": 0, "baseHeight": 22, "height": 6, "width": 8, "depth": 60, "yawDeg": 0 }
  ]
}
```

### Fields

* `id`: lowercase `a-z 0-9 - _`, unique. Names the ghost folder.
* `terrain.size`: metres, square, centred on the world origin (500 to 16000). Start and finish must be inside it. `heightResolution` is 65 to 2049. The terrain is generated from the noise settings and the seed, so the same file gives the same map everywhere. Pads are flattened to `plateHeight`.
* Every level sits in Red Feather Lakes country. `surroundWidth` is how far the terrain runs past the playable edge, `surroundHeight` how high the surrounding mountains rise, and `surroundBlend` how far inside the edge the rise begins. `rangeBearing` (default 200) is the compass bearing of the snow-streaked range on the horizon. `surroundHeight` 0 gives open country.
* `granite` (default 1, 0 to 2): how much bare rock breaks the surface. Outcrops stay off the pads and, when the gates are low, off the line between them. Boulders over about 2.6 m tall are solid.
* `lakes[]`: `x`, `z`, `radius` (mean, 10 to 2000 m; the shoreline wanders), `stretch` (above 1 lengthens it along `yawDeg`), `depth`. The surface lies 2.2 m below `valleyFloor`. Touching the water ends the run.
* `valleyFloor` (default 35): elevation of the open parks. Hills rise from it and only lakes lie below it.
* `treeLine` (default 170): metres above the valley floor where the forest thins out. Pads, gates, obstacles and low gate routes are kept clear.
* `solidTrees` (default false): when true, every scattered conifer registers a trunk collision cylinder — flying into the forest crashes the helicopter. Keep it off for gate levels where the forest frames the course; First Flight ships with it on.
* `domainWarp` (default 0.3, 0 = off): bends the hills with large-scale noise so they lean and branch.
* `ridgeBias` x `ridgedMultifractal`: how sharp the crests and how deep the draws are. Low values give rounded hills.
* `erosionIterations` (default 24, 0 = off): weathering. Rain cuts draws into the slopes and loose soil creeps to about 38 degrees; granite resists both. Deterministic.
* `masks[]`: designer mask — hand-placed polylines that steer the noise. `type` is `ridge` (raises relief along the line), `pass` (carves a gap through a ridge), or `valley` (cuts a low corridor). `widthMeters` is the full width of the affected band (minimum 10), `strength` a fraction of `maxHillHeight` added or removed (0 to 2), and `points` at least two world X/Z vertices. First Flight uses a ridge between the pads (the climb) and a long range to the south.
* Pads are painted, not modelled: an asphalt disc with an eggshell rim, the primalHORSE pH emblem as the helipad's H, and eight touchdown dots. Emblem and dots are turquoise on the start pad and eggshell on the finish pad. The emblem reads upright as you arrive. `plateRadius` is the flat radius in metres; the terrain flattening blends out to `plateBlendRadius`.
* Coordinates are `x` east, `z` north. `yawDeg` 0 faces +Z, 90 faces +X.
* `gates[].altitude` is metres **above the terrain** at the gate. A gate faces `yawDeg`; fly through the ring.
* `obstacles[]` are drawn as natural rock (weathered stone grey, sunk into the slope):
  * `box`: oriented box, uses `width` (local X), `depth` (local Z), `height`, `yawDeg`.
  * `pylon`: legacy type from old level files — collision only, nothing is drawn. Free-standing pillars read as artificial, so prefer letting the terrain and forest be the hazards.
  * `baseHeight` 0 stands on the ground, anything above lifts it (bridges, beams).
  * Keep obstacles at least about 3 m thick: collisions are tested once per physics tick, so a thin wall can be skipped at speed.
* Medal times are seconds; 0 means the medal is not set. Order is author, gold, silver, bronze.
* `timeLimit` 0 means no limit.

Files with errors are skipped with a warning in the Console (`[Levels]`) rather than stopping the game.

## Ghosts

* Your best run on a level is saved as `Ghosts/<levelId>/pb_<name>_<version>.ghost` (name from PlayerPrefs `lc_player_name`, defaulting to your OS user name).
* Your own ghost is turquoise. The four fastest other `.ghost` files in that folder race you too, each in its own colour with a name tag. Ghosts fade out when you get close.
* To race a friend, drop their `.ghost` into the same folder (menu: **Open ghost folder**). It joins when you close the menu.
* `G` cycles All / Off / Your best / Fastest. Splits and the live gap are measured against your own best run (in Fastest mode, against the fastest ghost), and keep working with ghosts hidden.
* A ghost only plays on the exact level version and rules it was recorded on: the key is a checksum of everything that affects play (terrain, wind, start, finish, gates, obstacles, rules) plus `GhostStorage.RulesVersion`. Editing the name or medals does not invalidate ghosts.
* The format is documented at the top of `Scripts/Level/Ghost.cs`: a small versioned binary with gate split times and a 25 Hz pose track locked to the race clock. It stores poses, not control inputs, and nothing in it is signed, so a shared ghost is honour-system until an online service verifies runs.

## Ideas for next

* A level editor: place gates and obstacles in the scene and save the JSON.
* Online leaderboards and ghost download, validated by replaying inputs.
* Per-level weather, cargo or slung loads, fuel limits.
