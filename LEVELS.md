# Levels, missions and ghosts

A level is one JSON file. The game loads every `*.json` in the **Levels folder** at start-up, and `N` / `B` switch between them in play.

## Where things live

Unity's `Application.persistentDataPath`:

| What | Folder |
|---|---|
| Levels | `<persistentDataPath>/Levels/*.json` |
| Ghosts | `<persistentDataPath>/Ghosts/<levelId>/*.ghost` |
| Personal bests | PlayerPrefs, key `lc_best_<levelId>_<levelHash>` |

Typical `persistentDataPath`: Linux `~/.config/unity3d/<Company>/<Product>`, Windows `%USERPROFILE%\AppData\LocalLow\<Company>\<Product>`. In the Editor, `Application.persistentDataPath` is printed by the `[Mission]` log line, and the built-in levels are written to the Levels folder the first time the game runs with that folder empty. To regenerate them, use the MissionManager's context menu **Rewrite Built-in Level Files**.

## The run

1. You start on pad A (green) with the engine spooling. The clock is stopped.
2. **The clock starts when the skids leave the ground.**
3. Fly through the gates in order (the yellow ring is next). Gates are discs: any path through the ring counts, in either direction.
4. Land and come to rest on pad B (yellow, with a beacon column) within `finishRadius` after all gates. The finish time is the moment you came to rest; the run is confirmed after `settleTime` (1.5 s) of staying still.
5. Crash into the ground, an obstacle or the rotor into anything, or exceed `timeLimit`, and the attempt ends. Press `R` to retry.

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
    "plateHeight": 30, "plateRadius": 40, "plateBlendRadius": 110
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
    { "type": "pylon", "x": 200, "z": 20, "baseHeight": 0, "height": 60, "radius": 4 },
    { "type": "box", "x": 600, "z": 0, "baseHeight": 22, "height": 6, "width": 8, "depth": 60, "yawDeg": 0 }
  ]
}
```

### Fields

* `id`: lowercase `a-z 0-9 - _`, unique. Names the ghost folder.
* `terrain.size`: metres, square, centred on the world origin (500 to 16000). Start and finish must be inside it. `heightResolution` is 65 to 2049. The terrain is generated from the noise settings and the seed, so the same file gives the same map everywhere. Pads are flattened to `plateHeight`.
* Coordinates are `x` east, `z` north. `yawDeg` 0 faces +Z, 90 faces +X.
* `gates[].altitude` is metres **above the terrain** at the gate. A gate faces `yawDeg`; fly through the ring.
* `obstacles[]`:
  * `pylon`: vertical cylinder, uses `radius` and `height`.
  * `box`: oriented box, uses `width` (local X), `depth` (local Z), `height`, `yawDeg`.
  * `baseHeight` 0 stands on the ground, anything above lifts it (bridges, beams).
  * Keep obstacles at least about 3 m thick: collisions are tested once per physics tick, so a thin wall can be skipped at speed.
* Medal times are seconds; 0 means the medal is not set. Order is author, gold, silver, bronze.
* `timeLimit` 0 means no limit.

Files with errors are skipped with a warning in the Console (`[Levels]`) rather than stopping the game.

## Ghosts

* Your best run on a level is saved as `Ghosts/<levelId>/pb_<name>.ghost` (name from PlayerPrefs `lc_player_name`, defaulting to your OS user name).
* The fastest `.ghost` in that folder with a matching level hash is the one that races you (a cyan, opaque copy of the helicopter for now). To race a friend, drop their `.ghost` into the same folder.
* A ghost only plays on the exact level version it was recorded on: the **level hash** is a checksum of everything that affects play (terrain, wind, start, finish, gates, obstacles, rules), not of the name, author or medal times. Edit the layout and old ghosts are ignored; editing the name or medals does not invalidate them.
* The format is documented at the top of `Scripts/Level/Ghost.cs`: a small versioned binary with gate split times and a 25 Hz pose track. It stores poses, not control inputs, and nothing in it is signed, so a shared ghost is honour-system until an online service verifies runs.

## Ideas for next

* A level editor: place gates and obstacles in the scene and save the JSON.
* Online leaderboards and ghost download, validated by replaying inputs.
* Transparent ghosts, per-level weather, cargo or slung loads, fuel limits.
