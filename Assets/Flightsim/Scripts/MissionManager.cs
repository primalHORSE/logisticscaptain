using System.Collections.Generic;
using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Runs a level: builds the world from a <see cref="LevelDefinition"/>, then judges
    /// the run, TrackMania style. Start on pad A, lift off (the clock starts), fly the
    /// gates in order, and come to rest on pad B. Crashing, or running out of time,
    /// ends the attempt. Finishing earns a medal and, if it is your best, records a
    /// ghost that races you next time.
    /// </summary>
    public class MissionManager : MonoBehaviour
    {
        public enum MissionStatus { Preparing, InFlight, Crashed, Failed, Complete }

        public static MissionManager Instance { get; private set; }

        [Header("Look")]
        public float padRadius = 14f;
        public Color padColorStart = new Color(0.1f, 0.8f, 0.2f, 1f);
        public Color padColorDest = new Color(1f, 0.85f, 0.1f, 1f);
        [Tooltip("Legacy: height of the old destination beacon column. No beacon is spawned any more.")]
        public float beaconHeight = 250f;

        [Header("Arrival")]
        [Tooltip("Seconds the craft must sit still on the finish pad before the run counts.")]
        public float settleTime = 1.5f;
        [Tooltip("Ground speed (m/s) below which the craft counts as stopped.")]
        public float settleSpeed = 0.5f;

        [Header("Ghost")]
        public bool ghostEnabled = true;

        private const string LastLevelKey = "lc_last_level";

        // ---- Level ----
        public IReadOnlyList<LevelDefinition> Levels => levels;
        public LevelDefinition Level { get; private set; }
        public int LevelIndex { get; private set; }
        public Transform startPad { get; private set; }
        public Transform destPad { get; private set; }
        public float StartHeadingDeg => Level != null ? Level.startHeadingDeg : 0f;
        public float arrivalRadius => Level != null ? Level.finishRadius : 30f;

        // ---- Run state ----
        public MissionStatus status { get; private set; } = MissionStatus.Preparing;
        public string failReason { get; private set; } = "";
        public float elapsed { get; private set; }
        public float finishTime { get; private set; }
        public Medal earnedMedal { get; private set; }
        public bool newPersonalBest { get; private set; }
        public float lastTouchdownSpeed { get; private set; }
        public bool lastLandingHard { get; private set; }

        // ---- Progress ----
        public int GateCount => gates.Count;
        public int GatesPassed { get; private set; }
        public Vector3 currentObjective { get; private set; }
        public string objectiveLabel { get; private set; } = "";
        public float distanceToObjective { get; private set; }  // horizontal, metres
        public float distanceToFinish { get; private set; }

        // ---- Records ----
        public float bestTimeSec { get; private set; } = float.MaxValue;   // your personal best on this level
        public float ghostTime => ghostPlayer != null && ghostPlayer.Data != null ? ghostPlayer.Data.finishTime : -1f;
        public string ghostName => ghostPlayer != null && ghostPlayer.Data != null ? ghostPlayer.Data.playerName : "";
        public bool hasSplit { get; private set; }
        public float splitDelta { get; private set; }   // seconds versus the ghost at the last gate (+ = behind)
        public float splitAge { get; private set; }

        private readonly List<LevelDefinition> levels = new List<LevelDefinition>();
        private readonly List<GateMarker> gates = new List<GateMarker>();
        private readonly List<float> gateTimes = new List<float>();

        private FlightState state;
        private HelicopterFlightModel flightModel;
        private GhostRecorder recorder;
        private GhostPlayer ghostPlayer;
        private Transform levelRoot;
        private string levelHash = "";
        private Vector3 prevCraftPos;
        private float settledFor;
        private float settleStart;

        private void Awake()
        {
            Instance = this;
            recorder = GetComponent<GhostRecorder>();
            if (recorder == null) recorder = gameObject.AddComponent<GhostRecorder>();
            ghostPlayer = GetComponent<GhostPlayer>();
            if (ghostPlayer == null) ghostPlayer = gameObject.AddComponent<GhostPlayer>();
        }

        private void Start()
        {
            state = FlightState.Instance;
            flightModel = FindFirstObjectByType<HelicopterFlightModel>();
            if (state != null)
            {
                state.OnCrash += HandleCrash;
                state.OnLanded += HandleLanded;
            }

            levels.Clear();
            levels.AddRange(LevelStorage.LoadAll());
            LevelStorage.RefreshChangedBuiltIns(levels);
            string last = PlayerPrefs.GetString(LastLevelKey, "");
            int start = Mathf.Max(0, levels.FindIndex(l => l.id == last));
            LoadLevel(start);
        }

        private void OnDestroy()
        {
            if (state != null)
            {
                state.OnCrash -= HandleCrash;
                state.OnLanded -= HandleLanded;
            }
            ObstacleWorld.Clear();
            if (levelRoot != null) DestroyLevelRoot();
            if (Instance == this) Instance = null;
        }

        /// <summary>Destroys the current level. GameObject destruction does not
        /// collect the runtime-created materials, so they are released explicitly.</summary>
        private void DestroyLevelRoot()
        {
            var materials = new List<Material>();
            foreach (Renderer r in levelRoot.GetComponentsInChildren<Renderer>(true))
            {
                Material m = r.sharedMaterial;
                if (m != null && !materials.Contains(m)) materials.Add(m);
            }
            foreach (MeshFilter f in levelRoot.GetComponentsInChildren<MeshFilter>(true))
                if (f.sharedMesh != null && f.sharedMesh.name == "Rock Wall") Destroy(f.sharedMesh);
            Destroy(levelRoot.gameObject);
            // Release only materials created at runtime, never assets referenced from the project.
            foreach (Material m in materials)
                if (!MaterialIsAsset(m)) Destroy(m);
        }

#if UNITY_EDITOR
        private static bool MaterialIsAsset(Material m) => UnityEditor.AssetDatabase.Contains(m);
#else
        private static bool MaterialIsAsset(Material m) => false;
#endif

        // ============================= LEVEL LOADING =============================

        public void NextLevel() => LoadLevel(LevelIndex + 1);
        public void PreviousLevel() => LoadLevel(LevelIndex - 1);

        public void LoadLevel(int index)
        {
            if (levels.Count == 0) return;
            LevelIndex = ((index % levels.Count) + levels.Count) % levels.Count;
            Level = levels[LevelIndex];
            levelHash = Level.GetContentHash();
            PlayerPrefs.SetString(LastLevelKey, Level.id);
            bestTimeSec = PlayerPrefs.HasKey(BestKey()) ? PlayerPrefs.GetFloat(BestKey()) : float.MaxValue;

            BuildWorld();
            RefreshGhost();
            Restart();
            Debug.Log($"[Mission] Loaded '{Level.name}' ({Level.id}), {gates.Count} gates, {ObstacleWorld.Count} obstacles.");
        }

        private void BuildWorld()
        {
            if (levelRoot != null) DestroyLevelRoot();
            levelRoot = new GameObject("Level_" + Level.id).transform;
            levelRoot.SetParent(transform, false);
            gates.Clear();

            WindSampler wind = WindSampler.Instance;
            if (wind != null)
            {
                wind.baseWind = Level.wind.baseWind;
                wind.gustAmount = Level.wind.gustAmount;
                wind.turbulence = Level.wind.turbulence;
            }

            TerrainGenerator generator = TerrainGenerator.Instance != null ? TerrainGenerator.Instance : FindFirstObjectByType<TerrainGenerator>();
            if (generator != null)
            {
                LevelTerrain t = Level.terrain;
                generator.terrainSize = t.size;
                generator.heightResolution = t.heightResolution;
                generator.maxHillHeight = t.maxHillHeight;
                generator.noiseSeed = t.noiseSeed;
                generator.octaves = t.octaves;
                generator.baseFrequency = t.baseFrequency;
                generator.persistence = t.persistence;
                generator.ridgeBias = t.ridgeBias;
                generator.domainWarp = t.domainWarp;
                generator.ridgedMultifractal = t.ridgedMultifractal;
                generator.erosionIterations = t.erosionIterations;
                generator.masks = t.masks ?? new List<TerrainMaskDef>();
                generator.plateHeight = t.plateHeight;
                generator.plateRadius = t.plateRadius;
                generator.plateBlendRadius = t.plateBlendRadius;
                generator.surroundWidth = t.surroundWidth;
                generator.surroundHeight = t.surroundHeight;
                generator.surroundBlend = t.surroundBlend;
                generator.valleyFloor = t.valleyFloor;
                generator.treeLine = t.treeLine;
                generator.granite = t.granite;
                generator.rangeBearing = t.rangeBearing;
                generator.lakes = t.lakes ?? new List<LakeDef>();
                generator.keepClear = Level.LowRoute();
                generator.originPlate = Level.start.ToVector2();
                generator.destPlate = Level.finish.ToVector2();
                generator.BuildTerrain();
            }

            startPad = LevelBuilder.CreatePad("StartPad", Level.start, padRadius, padColorStart, levelRoot);
            destPad = LevelBuilder.CreatePad("DestPad", Level.finish, padRadius, padColorDest, levelRoot);
            LevelBuilder.BuildObstacles(Level, levelRoot);
            for (int i = 0; i < Level.gates.Count; i++)
                gates.Add(LevelBuilder.CreateGate(Level.gates[i], i, levelRoot));

            LevelBuilder.SpawnScatter(Level);
        }

        private string BestKey() => "lc_best_" + Level.id + "_" + levelHash;

        private void RefreshGhost()
        {
            GhostData ghost = ghostEnabled ? GhostStorage.LoadFastest(Level.id, levelHash) : null;
            ghostPlayer.SetGhost(ghost);
        }

        // ============================= RUN CONTROL =============================

        [ContextMenu("Restart Mission")]
        public void Restart()
        {
            if (Level == null) return;
            recorder.Cancel();
            status = MissionStatus.Preparing;
            failReason = "";
            elapsed = 0f;
            finishTime = 0f;
            settledFor = 0f;
            earnedMedal = Medal.None;
            newPersonalBest = false;
            lastTouchdownSpeed = 0f;
            lastLandingHard = false;
            hasSplit = false;
            splitAge = 0f;
            GatesPassed = 0;
            gateTimes.Clear();
            RefreshObjective();

            if (flightModel == null) flightModel = FindFirstObjectByType<HelicopterFlightModel>();
            if (flightModel != null) flightModel.Restart();
            if (state != null && state.craftRoot != null) prevCraftPos = state.craftRoot.position;
        }

        private void Update()
        {
            if (state == null || state.craftRoot == null || Level == null || destPad == null) return;

            float dt = Time.deltaTime;
            Vector3 craft = state.craftRoot.position;
            if (hasSplit) splitAge += dt;

            distanceToFinish = HorizontalDistance(craft, destPad.position);
            distanceToObjective = HorizontalDistance(craft, currentObjective);

            switch (status)
            {
                case MissionStatus.Preparing:
                    // The clock starts once the skids have left the ground.
                    if (!state.grounded && !state.crashed) StartRun(craft);
                    break;
                case MissionStatus.InFlight:
                    TickRun(craft, dt);
                    break;
            }

            prevCraftPos = craft;
            ghostPlayer.Show(elapsed, status != MissionStatus.Preparing, craft);
        }

        private void StartRun(Vector3 craft)
        {
            status = MissionStatus.InFlight;
            elapsed = 0f;
            settledFor = 0f;
            prevCraftPos = craft;
            recorder.Begin(flightModel, state);
        }

        private void TickRun(Vector3 craft, float dt)
        {
            elapsed += dt;

            if (GatesPassed < gates.Count && gates[GatesPassed].Crossed(prevCraftPos, craft))
                PassGate();

            if (Level.timeLimit > 0f && elapsed > Level.timeLimit)
            {
                Fail("TIME UP");
                return;
            }

            bool resting = state.grounded && !state.crashed
                        && distanceToFinish <= Level.finishRadius
                        && state.groundSpeed < settleSpeed;
            bool allGates = GatesPassed >= gates.Count;
            if (resting && allGates)
            {
                if (settledFor <= 0f) settleStart = elapsed; // the moment the craft came to rest
                settledFor += dt;
                if (settledFor >= settleTime) Complete(settleStart);
            }
            else
            {
                settledFor = 0f;
            }
        }

        private void PassGate()
        {
            int index = GatesPassed;
            gateTimes.Add(elapsed);
            GatesPassed++;

            GhostData ghost = ghostPlayer.Data;
            if (ghost != null && index < ghost.gateTimes.Length)
            {
                splitDelta = elapsed - ghost.gateTimes[index];
                hasSplit = true;
                splitAge = 0f;
            }
            RefreshObjective();
        }

        private void RefreshObjective()
        {
            for (int i = 0; i < gates.Count; i++)
                gates[i].SetState(i < GatesPassed ? GateState.Passed : (i == GatesPassed ? GateState.Next : GateState.Pending));

            if (GatesPassed < gates.Count)
            {
                currentObjective = gates[GatesPassed].Center;
                objectiveLabel = "GATE " + (GatesPassed + 1) + "/" + gates.Count;
            }
            else
            {
                currentObjective = destPad != null ? destPad.position : Vector3.zero;
                objectiveLabel = "LAND";
            }
        }

        private void Complete(float time)
        {
            status = MissionStatus.Complete;
            finishTime = time;
            earnedMedal = Level.MedalFor(time);

            if (time < bestTimeSec)
            {
                newPersonalBest = true;
                bestTimeSec = time;
                PlayerPrefs.SetFloat(BestKey(), time);
                PlayerPrefs.Save();

                GhostData data = recorder.Finish(Level.id, levelHash, GhostStorage.PlayerName, time, gateTimes);
                GhostStorage.SavePersonalBest(data);
                RefreshGhost();
            }
            else
            {
                recorder.Cancel();
            }
            Debug.Log($"[Mission] '{Level.name}' complete in {time:F2} s, medal {earnedMedal}{(newPersonalBest ? ", new personal best" : "")}.");
        }

        private void Fail(string reason)
        {
            status = MissionStatus.Failed;
            failReason = reason;
            recorder.Cancel();
        }

        private void HandleLanded(float closingSpeed)
        {
            lastTouchdownSpeed = closingSpeed;
            lastLandingHard = state != null && closingSpeed > state.config.landingMaxSinkSpeed;
        }

        private void HandleCrash(float severity)
        {
            if (status == MissionStatus.Complete) return;
            status = MissionStatus.Crashed;
            recorder.Cancel();
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        [ContextMenu("Rewrite Built-in Level Files")]
        private void RewriteBuiltIns()
        {
            LevelStorage.RewriteBuiltIns();
            Debug.Log("[Mission] Built-in levels rewritten to " + LevelStorage.LevelsFolder);
        }
    }
}
